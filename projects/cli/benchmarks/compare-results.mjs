#!/usr/bin/env node
// Reports on a result file written by scripts/Measure-CliPerformance.ps1:
// operations that fail, scaling of counters across fixture tiers, counters
// against the committed baseline, and timings against an earlier run.
// Everything here is report-only. Findings never change the exit code; only
// unreadable or invalid input does.

import { appendFileSync, readFileSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { validate } from './schema-validator.mjs'

export const resultSchema = JSON.parse(
  readFileSync(new URL('./results.schema.json', import.meta.url), 'utf8')
)

const defaultExpectedFailures = fileURLToPath(
  new URL('./expected-failures.json', import.meta.url)
)

const states = ['cold', 'warm']
const failedStatuses = new Set(['failed', 'timed-out'])

// Counters Luna decides itself, plus every Git fetch at any depth. Counts of
// other Git child processes depend on the installed Git and stay out of the
// baseline; the scaling report still covers them.
const baselinePrefixes = ['git.direct.', 'oci.']
const baselineNames = new Set([
  'git.command.fetch',
  'git.processes.direct',
  'git.provider.requests'
])

// A timing only counts as changed when it moves by more than both limits.
const noiseDeviations = 3
const noiseFraction = 0.1
const minimumComparableSamples = 3

export function isBaselineCounter(name) {
  return (
    baselineNames.has(name) ||
    baselinePrefixes.some((prefix) => name.startsWith(prefix))
  )
}

export function median(values) {
  if (values.length === 0) return null
  const sorted = [...values].sort((left, right) => left - right)
  const middle = Math.floor(sorted.length / 2)
  return sorted.length % 2 === 1
    ? sorted[middle]
    : (sorted[middle - 1] + sorted[middle]) / 2
}

/** The statistics the harness records; used to cross-check its output. */
export function summarize(values) {
  if (values.length === 0) return null
  const mean = values.reduce((sum, value) => sum + value, 0) / values.length
  const center = median(values)
  const variance =
    values.length < 2
      ? null
      : values.reduce((sum, value) => sum + (value - mean) ** 2, 0) /
        (values.length - 1)
  return {
    n: values.length,
    min: Math.min(...values),
    max: Math.max(...values),
    mean,
    median: center,
    mad: median(values.map((value) => Math.abs(value - center))),
    cv: variance === null || mean === 0 ? null : Math.sqrt(variance) / mean,
    values
  }
}

export function validateResults(result) {
  return validate(result, resultSchema)
}

/** Operations with at least a cold sample, whatever happened afterwards. */
function measured(result) {
  return result.measurements.filter((measurement) => measurement.cold)
}

function failureOf(result, measurement) {
  return result.failures.find(
    (failure) => failure.measurement === measurement.id
  )
}

/**
 * The counters of one state. A command that failed still left its trace files
 * and registry log lines, so its counters stand in when no sample succeeded.
 * They are a lower bound: the command stopped early.
 */
function stateCounters(result, measurement, state) {
  if (measurement[state]) {
    return { values: measurement[state].counters.values, failed: false }
  }
  const failure = failureOf(result, measurement)
  return failure?.state === state && failure.counters
    ? { values: failure.counters, failed: true }
    : null
}

/**
 * Compares each counter of the same operation across fixture tiers. A counter
 * that rises with the number of targets means per-target work, such as one Git
 * fetch per file. The check reads no clock, so runner noise cannot hide it, and
 * it includes the counters of commands that failed.
 */
export function analyzeScaling(result) {
  const groups = new Map()
  for (const measurement of result.measurements) {
    if (measurement.tier === null) continue
    const key = `${measurement.scenario}/${measurement.operation}`
    groups.set(key, [...(groups.get(key) ?? []), measurement])
  }

  const findings = []
  let checked = 0
  let comparedGroups = 0
  for (const [operation, measurements] of groups) {
    measurements.sort((left, right) => left.tier - right.tier)
    let compared = false
    for (const state of states) {
      const entries = measurements
        .map((measurement) => ({
          tier: measurement.tier,
          counters: stateCounters(result, measurement, state)
        }))
        .filter((entry) => entry.counters)
      if (entries.length < 2) continue
      compared = true
      const tiers = entries.map((entry) => entry.tier)
      const failedTiers = entries
        .filter((entry) => entry.counters.failed)
        .map((entry) => entry.tier)
      const names = new Set(
        entries.flatMap((entry) => Object.keys(entry.counters.values))
      )
      for (const counter of [...names].sort()) {
        const values = entries.map(
          (entry) => entry.counters.values[counter] ?? 0
        )
        checked++
        if (values.every((value) => value === values[0])) continue
        const rising = values.every(
          (value, index) => index === 0 || value >= values[index - 1]
        )
        findings.push({
          operation,
          state,
          counter,
          tiers,
          values,
          failedTiers,
          trend: rising ? 'grows' : 'varies',
          perTarget:
            (values.at(-1) - values[0]) / (tiers.at(-1) - tiers[0] || 1)
        })
      }
    }
    if (compared) comparedGroups++
  }
  return { groups: comparedGroups, checked, findings }
}

function baselineCounters(values) {
  return Object.fromEntries(
    Object.entries(values)
      .filter(([name]) => isBaselineCounter(name))
      .sort(([left], [right]) => (left < right ? -1 : 1))
  )
}

/** The committed counter baseline for a result file. */
export function createCounterBaseline(result) {
  const counters = {}
  for (const measurement of measured(result)) {
    const entry = {}
    for (const state of states) {
      if (measurement[state]) {
        entry[state] = baselineCounters(measurement[state].counters.values)
      }
    }
    counters[measurement.id] = entry
  }
  return {
    schemaVersion: 1,
    kind: 'lunapack-cli-benchmark-counter-baseline',
    source: {
      lunaVersion: result.environment.lunaVersion,
      gitVersion: result.environment.gitVersion,
      zotVersion: result.environment.zotVersion,
      runtimeIdentifier: result.environment.runtimeIdentifier,
      commit: result.environment.commit
    },
    fixtures: result.fixtures.components,
    counters
  }
}

function requireBaseline(baseline) {
  if (
    baseline?.schemaVersion !== 1 ||
    baseline.kind !== 'lunapack-cli-benchmark-counter-baseline'
  ) {
    throw new Error('The counter baseline is not a version 1 baseline file.')
  }
}

/** Exact comparison of the baseline counters. Differences are reported, never gated. */
export function compareCounters(result, baseline) {
  requireBaseline(baseline)

  const differences = []
  const unstable = []
  const unbaselined = []
  let compared = 0
  let comparedCounters = 0
  for (const measurement of measured(result)) {
    for (const state of states) {
      const group = measurement[state]
      if (!group) continue
      const names = Object.keys(group.counters.unstable).filter(
        isBaselineCounter
      )
      if (names.length > 0) {
        unstable.push({ measurement: measurement.id, state, counters: names })
      }
    }
    const expected = baseline.counters[measurement.id]
    if (!expected) {
      unbaselined.push(measurement.id)
      continue
    }
    compared++
    for (const state of states) {
      if (!measurement[state] || !expected[state]) continue
      const current = baselineCounters(measurement[state].counters.values)
      const names = new Set([
        ...Object.keys(current),
        ...Object.keys(expected[state])
      ])
      for (const counter of [...names].sort()) {
        const was = expected[state][counter] ?? 0
        const now = current[counter] ?? 0
        comparedCounters++
        if (was !== now) {
          differences.push({
            measurement: measurement.id,
            state,
            counter,
            baseline: was,
            current: now
          })
        }
      }
    }
  }

  // A baseline operation without a cold sample failed, ran out of time, is not
  // part of this run's configuration, or is missing although the configuration
  // covers it: the harness no longer issues it. The four are different findings.
  const byId = new Map(
    result.measurements.map((measurement) => [measurement.id, measurement])
  )
  const missing = Object.keys(baseline.counters).filter(
    (id) => !byId.get(id)?.cold
  )
  const { scenarios, tiers } = result.configuration
  const configured = (id) => {
    const [scenario, second] = id.split('/')
    const tier = /^t([0-9]+)$/.exec(second)
    return (
      scenarios.includes(scenario) && (!tier || tiers.includes(Number(tier[1])))
    )
  }
  const sharedFixtures = Object.keys(baseline.fixtures ?? {}).filter(
    (name) => name in result.fixtures.components
  )
  return {
    compared,
    comparedCounters,
    failed: missing.filter((id) => failedStatuses.has(byId.get(id)?.status)),
    skipped: missing.filter((id) => byId.get(id)?.status === 'skipped'),
    notInRun: missing.filter((id) => !byId.has(id) && !configured(id)),
    absent: missing.filter((id) => !byId.has(id) && configured(id)),
    unbaselined,
    differences,
    unstable,
    fixtures: {
      compared: sharedFixtures.length,
      differing: sharedFixtures.filter(
        (name) => baseline.fixtures[name] !== result.fixtures.components[name]
      )
    }
  }
}

/** The line of a command's output that names the error. */
export function failureLine(message) {
  const lines = message
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean)
  const index = lines.findIndex((line) => /^(error|fatal)\b/i.test(line))
  // Luna wraps long errors, so the lines after the first belong to it.
  return (index >= 0 ? lines.slice(index) : lines.slice(-1))
    .join(' ')
    .slice(0, 300)
}

export function readExpectedFailures(document) {
  if (
    document?.schemaVersion !== 1 ||
    document.kind !== 'lunapack-cli-benchmark-expected-failures' ||
    !Array.isArray(document.failures)
  ) {
    throw new Error(
      'The expected failures are not a version 1 expected-failures file.'
    )
  }
  const text = (value) => typeof value === 'string' && value.trim().length > 0
  document.failures.forEach((entry, index) => {
    const reject = (problem) => {
      throw new Error(`Expected failure ${index + 1} ${problem}.`)
    }
    if (entry === null || typeof entry !== 'object' || Array.isArray(entry)) {
      reject('is not an object')
    }
    // Without text to look for, an entry would cover every failure.
    for (const name of ['measurement', 'reason', 'match']) {
      if (!text(entry[name])) reject(`needs text in "${name}"`)
    }
    if ((entry.issue ?? null) !== null && !text(entry.issue)) {
      reject('needs "issue" to be text or null')
    }
  })
  return document.failures
}

/**
 * Separates operations that fail from those known to fail. A failure outside
 * the list is the finding: an operation that worked before no longer does.
 * An entry names the operation and, in `match`, text its output must contain.
 * Where the failed command left counters, those above the baseline are named,
 * so a command that fails because it does too much work says so.
 */
export function analyzeFailures(result, expectedFailures = [], baseline) {
  if (baseline) requireBaseline(baseline)
  const expectedById = new Map(
    expectedFailures.map((entry) => [entry.measurement, entry])
  )
  const unexpected = []
  const expected = []
  const harness = []
  for (const failure of result.failures) {
    if (failure.measurement === null) {
      harness.push(failure.message)
      continue
    }
    const known = expectedById.get(failure.measurement)
    // An entry covers one defect. The same operation failing in another way,
    // or running into the command timeout, is a new failure.
    const spaces = (text) => text.replace(/\s+/g, ' ')
    if (
      known?.match &&
      !failure.timedOut &&
      spaces(failure.message).includes(spaces(known.match))
    ) {
      expected.push({
        measurement: failure.measurement,
        reason: known.reason,
        issue: known.issue ?? null
      })
      continue
    }
    const baselineEntry = baseline?.counters[failure.measurement]
    const reference = baselineEntry?.[failure.state] ?? baselineEntry?.cold
    unexpected.push({
      measurement: failure.measurement,
      state: failure.state,
      exitCode: failure.exitCode,
      timedOut: failure.timedOut,
      message: failureLine(failure.message),
      inBaseline: Boolean(baselineEntry),
      counters: failure.counters,
      aboveBaseline:
        failure.counters && reference
          ? Object.entries(baselineCounters(failure.counters))
              .filter(([name, value]) => value > (reference[name] ?? 0))
              .map(([counter, value]) => ({
                counter,
                baseline: reference[counter] ?? 0,
                atFailure: value
              }))
          : []
    })
  }
  const failing = new Set(result.failures.map((failure) => failure.measurement))
  return {
    unexpected,
    expected,
    // Listed so the entry gets removed once the defect is fixed.
    noLongerFailing: measured(result)
      .map((measurement) => measurement.id)
      .filter((id) => expectedById.has(id) && !failing.has(id)),
    harness
  }
}

function classify(current, previous) {
  if (
    current.n < minimumComparableSamples ||
    previous.n < minimumComparableSamples
  ) {
    return 'too-few-samples'
  }
  const delta = current.median - previous.median
  const noise = Math.max(
    noiseDeviations * Math.max(current.mad, previous.mad),
    noiseFraction * previous.median
  )
  if (Math.abs(delta) <= noise) return 'within-noise'
  return delta > 0 ? 'higher' : 'lower'
}

/**
 * Compares medians with an earlier run, normally the latest one from main on the
 * same runtime identifier. Hosted runners differ from run to run, so a change is
 * only named when it exceeds three median absolute deviations and ten percent.
 */
export function compareTimings(result, previous) {
  const notes = []
  const current = result.environment
  const earlier = previous.environment
  const comparable = current.runtimeIdentifier === earlier.runtimeIdentifier
  if (!comparable) {
    notes.push(
      `Runtime identifiers differ (${earlier.runtimeIdentifier} then, ${current.runtimeIdentifier} now).`
    )
  }
  for (const [label, key] of [
    ['Git', 'gitVersion'],
    ['Processor count', 'processorCount'],
    ['Operating system', 'osDescription']
  ]) {
    if (current[key] !== earlier[key]) {
      notes.push(
        `${label} differs (${earlier[key]} then, ${current[key]} now).`
      )
    }
  }
  if (result.fixtures.digest !== previous.fixtures.digest) {
    notes.push('Fixture sets differ; only shared measurements are compared.')
  }

  const rows = []
  if (comparable) {
    const earlierMeasurements = new Map(
      measured(previous).map((measurement) => [measurement.id, measurement])
    )
    for (const measurement of measured(result)) {
      const before = earlierMeasurements.get(measurement.id)
      if (!before) continue
      for (const state of states) {
        for (const metric of ['wallSeconds', 'peakMemoryBytes']) {
          const now = measurement[state]?.[metric]
          const then = before[state]?.[metric]
          if (!now || !then) continue
          rows.push({
            measurement: measurement.id,
            state,
            metric,
            previous: then.median,
            current: now.median,
            ratio: then.median === 0 ? null : now.median / then.median,
            classification: classify(now, then)
          })
        }
      }
    }
  }
  return {
    comparable,
    notes,
    previous: {
      commit: earlier.commit,
      lunaVersion: earlier.lunaVersion,
      generatedAt: previous.generatedAt
    },
    rows
  }
}

const controlCharacters = /[\u0000-\u001f\u007f-\u009f]+/g

/**
 * Text from a result file for the job summary. Command output and an earlier
 * result from the cache are not trusted: control characters are dropped and
 * characters that Markdown or HTML would interpret are escaped.
 */
export function plain(value) {
  return String(value ?? '')
    .replace(controlCharacters, ' ')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/[\\`*_{}[\]()|~#@!]/g, '\\$&')
    .trim()
}

/** A code span. Nothing is interpreted inside one except its own delimiter. */
export function code(value) {
  const text = String(value ?? '')
    .replace(controlCharacters, ' ')
    .replace(/[`|]/g, ' ')
    .trim()
  return `\`${text || ' '}\``
}

function seconds(value) {
  return value === null || value === undefined ? '' : value.toFixed(3)
}

function percent(value) {
  return value === null || value === undefined
    ? ''
    : `${(value * 100).toFixed(1)}%`
}

function mebibytes(statistics) {
  return statistics ? (statistics.median / 1048576).toFixed(1) : ''
}

function counterPair(measurement, name) {
  const groups = states
    .map((state) => measurement[state]?.counters.values)
    .filter(Boolean)
  // Empty when the operation has nothing to do with this counter at all.
  if (!groups.some((values) => name in values)) return ''
  const values = groups.map((group) => group[name] ?? 0)
  return values.every((value) => value === values[0])
    ? `${values[0]}`
    : values.join(' / ')
}

function table(header, alignment, rows) {
  return [
    `| ${header.join(' | ')} |`,
    `| ${alignment.join(' | ')} |`,
    ...rows.map((row) => `| ${row.join(' | ')} |`)
  ]
}

function failureOutcome(failure) {
  if (failure.timedOut) return `${failure.state} command timed out`
  return failure.exitCode === null
    ? `${failure.state} failed`
    : `${failure.state} exit code ${failure.exitCode}`
}

function growingBaselineCounters(scaling) {
  return (scaling?.findings ?? []).filter(
    (finding) => finding.trend === 'grows' && isBaselineCounter(finding.counter)
  )
}

function idList(ids, limit = 10) {
  return (
    ids.slice(0, limit).map(code).join(', ') +
    (ids.length > limit ? ` and ${ids.length - limit} more` : '')
  )
}

/** The findings that need a reader, before any table. */
function renderFindings(result, { scaling, counters, failures }) {
  const lines = []
  for (const message of failures?.harness ?? []) {
    lines.push(`- **The harness failed:** ${code(failureLine(message))}`)
  }
  // A report without samples must not read as a clean one.
  const nothingMeasured = measured(result).length === 0
  if (nothingMeasured) {
    lines.push(
      '- **No operation was measured.** No operation has a cold sample, so this report says nothing about the CLI.'
    )
  } else if (counters?.comparedCounters === 0) {
    lines.push(
      '- **No counter was compared with the committed baseline.** None of the measured operations has baseline counters.'
    )
  }
  if (counters?.absent.length > 0) {
    lines.push(
      `- **${counters.absent.length} baseline operations are missing from the result** although its tiers and scenarios cover them: ` +
        `${idList(counters.absent)}. The harness no longer runs them, or the baseline is out of date.`
    )
  }
  if (failures?.unexpected.length > 0) {
    lines.push(
      `- **${failures.unexpected.length} operations fail that are not expected to.** See [New failures](#new-failures).`
    )
  }
  const growing = growingBaselineCounters(scaling)
  if (growing.length > 0) {
    const operations = [...new Set(growing.map((finding) => finding.operation))]
    lines.push(
      `- **Requests or processes grow with the number of targets** in ${operations.map(code).join(', ')}. ` +
        'See [Counter scaling across tiers](#counter-scaling-across-tiers).'
    )
  }
  if (counters?.differences.length > 0) {
    lines.push(
      `- **${counters.differences.length} counters differ from the committed baseline.** ` +
        'See [Counters against the committed baseline](#counters-against-the-committed-baseline).'
    )
  }
  if (failures?.noLongerFailing.length > 0) {
    lines.push(
      `- ${failures.noLongerFailing.length} operations listed as expected failures now pass: ` +
        `${failures.noLongerFailing.map(code).join(', ')}. Remove them from \`expected-failures.json\`.`
    )
  }
  if (lines.length > 0) return ['#### Findings', '', ...lines, '']
  // Only what was actually checked is called clean.
  const clean = [
    `no unexpected failure in ${measured(result).length} measured operations`
  ]
  if (scaling?.groups > 0) {
    clean.push('no baseline counter that grows with the number of targets')
  }
  if (counters) {
    clean.push(
      `no difference from the counter baseline in ${counters.compared} compared operations`
    )
  }
  return ['#### Findings', '', `None: ${clean.join('; ')}.`, '']
}

/** Markdown for the job summary. */
export function renderSummary(
  result,
  { scaling, counters, failures, timings } = {}
) {
  const { environment, configuration, metrics } = result
  const lines = [
    `### Luna CLI benchmarks (${plain(environment.runtimeIdentifier)}), report only`,
    '',
    `Luna ${plain(environment.lunaVersion)}, Git ${plain(environment.gitVersion)}, Zot ${plain(environment.zotVersion ?? 'not used')}, ` +
      `${environment.processorCount} processors, ${plain(environment.osDescription)}` +
      (environment.runner.image
        ? `, image ${plain(environment.runner.image)} ${plain(environment.runner.imageVersion)}`.trimEnd()
        : '') +
      '.',
    '',
    `Tiers ${configuration.tiers.join(', ')}; ${configuration.coldSamples} cold and up to ${configuration.warmSamples} warm samples per operation; ` +
      `${configuration.ociTags} OCI tags; fixtures ${code(result.fixtures.digest.slice(0, 19))}; ` +
      `${result.totalSeconds.toFixed(0)} s in total.`,
    ''
  ]
  if (!result.finished) {
    lines.push(
      '**The harness did not finish.** This is the last result it wrote; operations it had not reached read as skipped.',
      ''
    )
  }
  const count = (status) =>
    result.measurements.filter((measurement) => measurement.status === status)
      .length
  if (count('skipped') + count('partial') > 0) {
    lines.push(
      (configuration.timeBudgetSeconds > 0 && result.finished
        ? `The time budget of ${configuration.timeBudgetSeconds} s ended before every sample was taken: `
        : 'Not every sample was taken: ') +
        `${count('skipped')} operations were not measured and ${count('partial')} have fewer than ${configuration.warmSamples} warm samples. ` +
        'Counters need one sample, so they are complete for every operation that has a cold sample.',
      ''
    )
  }
  // A command that hangs when little of the budget is left ends this way and
  // not as timed out. Listing it with its running time keeps that visible.
  const stopped = result.measurements.filter(
    (measurement) => measurement.budgetStop
  )
  if (stopped.length > 0) {
    lines.push(
      'Stopped by the time budget while running: ' +
        stopped
          .map(
            (measurement) =>
              `${code(measurement.id)} (${measurement.budgetStop.state} command, after ${measurement.budgetStop.seconds.toFixed(0)} s)`
          )
          .join(', ') +
        `. Such a command is not counted as failed or timed out; the command timeout is ${configuration.commandTimeoutSeconds} s.`,
      ''
    )
  }
  for (const [name, metric] of Object.entries(metrics)) {
    if (!metric.available) {
      lines.push(
        `Metric ${code(name)} is unavailable: ${plain(metric.reason)}.`,
        ''
      )
    }
  }
  if (metrics.peakMemory.available) {
    lines.push(`Peak memory scope: ${plain(metrics.peakMemory.scope)}.`, '')
  }

  lines.push(...renderFindings(result, { scaling, counters, failures }))

  if (failures?.unexpected.length > 0) {
    lines.push(
      '#### New failures',
      '',
      'These operations are not listed in `expected-failures.json`. Counters are those of the failed command up to the point where it stopped.',
      '',
      ...table(
        [
          'Operation',
          'Outcome',
          'In baseline',
          'Git fetches',
          'Git processes',
          'OCI requests',
          'Above baseline',
          'Error'
        ],
        ['---', '---', '---', '---:', '---:', '---:', '---', '---'],
        failures.unexpected.map((failure) => [
          code(failure.measurement),
          failureOutcome(failure),
          failure.inBaseline ? 'yes' : 'no',
          `${failure.counters?.['git.command.fetch'] ?? ''}`,
          `${failure.counters?.['git.processes.total'] ?? ''}`,
          `${failure.counters?.['oci.requests.total'] ?? ''}`,
          failure.aboveBaseline
            .map(
              (entry) =>
                `${code(entry.counter)} ${entry.baseline} to ${entry.atFailure}`
            )
            .join(', '),
          code(failure.message)
        ])
      ),
      ''
    )
  }

  lines.push(
    '#### Measurements',
    '',
    ...table(
      [
        'Operation',
        'Cold median s',
        'Warm median s',
        'Warm MAD s',
        'Warm CV',
        'Samples',
        'Peak MiB',
        'Git processes',
        'Git fetches',
        'OCI requests'
      ],
      [
        '---',
        '---:',
        '---:',
        '---:',
        '---:',
        '---:',
        '---:',
        '---:',
        '---:',
        '---:'
      ],
      result.measurements.map((measurement) =>
        measurement.cold
          ? [
              code(measurement.id) +
                (measurement.status === 'completed'
                  ? ''
                  : ` (${measurement.status})`),
              seconds(measurement.cold.wallSeconds.median),
              seconds(measurement.warm?.wallSeconds.median),
              seconds(measurement.warm?.wallSeconds.mad),
              percent(measurement.warm?.wallSeconds.cv),
              `${measurement.cold.wallSeconds.n} + ${measurement.warm?.wallSeconds.n ?? 0}`,
              mebibytes(measurement.warm?.peakMemoryBytes),
              counterPair(measurement, 'git.processes.total'),
              counterPair(measurement, 'git.command.fetch'),
              counterPair(measurement, 'oci.requests.total')
            ]
          : [
              code(measurement.id),
              measurement.status,
              '',
              '',
              '',
              '',
              '',
              '',
              '',
              ''
            ]
      )
    ),
    '',
    'Samples are cold + warm. Counter cells show one number when cold and warm agree, otherwise cold / warm.',
    ''
  )

  if (failures?.expected.length > 0) {
    lines.push('#### Expected failures', '')
    for (const failure of failures.expected) {
      lines.push(
        `- ${code(failure.measurement)}: ${plain(failure.reason)}` +
          (failure.issue ? ` (${plain(failure.issue)})` : '')
      )
    }
    lines.push('')
  }

  if (scaling) {
    lines.push('#### Counter scaling across tiers', '')
    if (scaling.groups === 0) {
      lines.push(
        'Fewer than two tiers were measured, so there is nothing to compare.',
        ''
      )
    } else if (scaling.findings.length === 0) {
      lines.push(
        `All ${scaling.checked} counters in ${scaling.groups} operations are the same at every tier.`,
        ''
      )
    } else {
      lines.push(
        `${scaling.findings.length} of ${scaling.checked} counters change with the tier. ` +
          'A counter that grows with the number of targets points to per-target work. ' +
          'A tier marked with * failed; its counters stop where the command stopped.',
        '',
        ...table(
          [
            'Operation',
            'State',
            'Counter',
            'Tiers',
            'Values',
            'Trend',
            'Per target'
          ],
          ['---', '---', '---', '---', '---', '---', '---:'],
          scaling.findings.map((finding) => [
            code(finding.operation),
            finding.state,
            code(finding.counter),
            finding.tiers
              .map((tier) =>
                finding.failedTiers.includes(tier) ? `${tier}\\*` : `${tier}`
              )
              .join(', '),
            finding.values.join(', '),
            finding.trend,
            finding.perTarget.toFixed(3)
          ])
        ),
        ''
      )
    }
  }

  if (counters) {
    lines.push('#### Counters against the committed baseline', '')
    lines.push(
      `${counters.compared} operations and ${counters.comparedCounters} counters compared; ${counters.differences.length} counters differ. ` +
        `Of the other baseline operations, ${counters.failed.length} failed, ` +
        `${counters.skipped.length} were skipped for lack of time, ` +
        `${counters.notInRun.length} are not part of this run's configuration, and ` +
        `${counters.absent.length} are missing although the configuration covers them. ` +
        `${counters.unbaselined.length} measured operations have no baseline.`,
      ''
    )
    if (counters.absent.length > 0) {
      lines.push(
        `Missing from the result: ${counters.absent.map(code).join(', ')}.`,
        ''
      )
    }
    if (counters.fixtures.differing.length > 0) {
      lines.push(
        `Fixture content differs from the baseline for: ${counters.fixtures.differing.map(code).join(', ')}.`,
        ''
      )
    }
    if (counters.differences.length > 0) {
      lines.push(
        ...table(
          ['Operation', 'State', 'Counter', 'Baseline', 'Current'],
          ['---', '---', '---', '---:', '---:'],
          counters.differences.map((difference) => [
            code(difference.measurement),
            difference.state,
            code(difference.counter),
            `${difference.baseline}`,
            `${difference.current}`
          ])
        ),
        ''
      )
    }
    for (const entry of counters.unstable) {
      lines.push(
        `- ${code(entry.measurement)} (${entry.state}) differs between samples: ${entry.counters.map(code).join(', ')}`
      )
    }
    if (counters.unstable.length > 0) lines.push('')
  }

  lines.push('#### Timings and memory against an earlier run', '')
  if (!timings) {
    lines.push('No earlier result was available, so there is no baseline.', '')
  } else {
    lines.push(
      `Earlier run: Luna ${plain(timings.previous.lunaVersion)}, commit ${plain(timings.previous.commit ?? 'unknown')}, ${plain(timings.previous.generatedAt)}.`,
      ''
    )
    for (const note of timings.notes) lines.push(`- ${plain(note)}`)
    if (timings.notes.length > 0) lines.push('')
    const changed = timings.rows.filter((row) =>
      ['higher', 'lower'].includes(row.classification)
    )
    const judged = timings.rows.filter(
      (row) => row.classification !== 'too-few-samples'
    )
    if (timings.comparable) {
      lines.push(
        `${changed.length} of ${judged.length} medians moved by more than ${noiseDeviations} MAD and ${noiseFraction * 100}%. ` +
          `${timings.rows.length - judged.length} have fewer than ${minimumComparableSamples} samples and are not judged.`,
        ''
      )
    }
    if (changed.length > 0) {
      lines.push(
        ...table(
          [
            'Operation',
            'State',
            'Metric',
            'Earlier',
            'Current',
            'Ratio',
            'Change'
          ],
          ['---', '---', '---', '---:', '---:', '---:', '---'],
          changed.map((row) => [
            code(row.measurement),
            row.state,
            row.metric,
            row.metric === 'wallSeconds'
              ? seconds(row.previous)
              : (row.previous / 1048576).toFixed(1),
            row.metric === 'wallSeconds'
              ? seconds(row.current)
              : (row.current / 1048576).toFixed(1),
            row.ratio === null ? '' : row.ratio.toFixed(2),
            row.classification
          ])
        ),
        ''
      )
    }
  }
  return lines.join('\n') + '\n'
}

function readJson(path, description) {
  try {
    return JSON.parse(readFileSync(path, 'utf8'))
  } catch (error) {
    throw new Error(`Unable to read ${description} '${path}': ${error.message}`)
  }
}

function parseArguments(argv) {
  const names = new Set([
    'results',
    'baseline-counters',
    'expected-failures',
    'previous',
    'summary',
    'report',
    'write-baseline'
  ])
  const options = {}
  for (let index = 0; index < argv.length; index += 2) {
    const name = argv[index]?.replace(/^--/, '')
    if (!argv[index]?.startsWith('--') || !names.has(name)) {
      throw new Error(`Unknown option: ${argv[index]}`)
    }
    if (argv[index + 1] === undefined) {
      throw new Error(`Option --${name} needs a value.`)
    }
    options[name] = argv[index + 1]
  }
  if (!options.results) {
    throw new Error(
      'Usage: compare-results.mjs --results <file> [--baseline-counters <file>] ' +
        '[--expected-failures <file>] [--previous <file>] [--summary <file>] ' +
        '[--report <file>] [--write-baseline <file>]'
    )
  }
  return options
}

export function run(argv) {
  const options = parseArguments(argv)
  const result = readJson(options.results, 'benchmark results')
  const errors = validateResults(result)
  if (errors.length > 0) {
    throw new Error(
      `Benchmark results do not match schema version 1:\n${errors.slice(0, 20).join('\n')}`
    )
  }

  const baseline = options['baseline-counters']
    ? readJson(options['baseline-counters'], 'counter baseline')
    : undefined
  const scaling = analyzeScaling(result)
  const counters = baseline ? compareCounters(result, baseline) : undefined
  const failures = analyzeFailures(
    result,
    readExpectedFailures(
      readJson(
        options['expected-failures'] ?? defaultExpectedFailures,
        'expected failures'
      )
    ),
    baseline
  )

  let timings
  let previousError
  if (options.previous) {
    // An unusable earlier result must not hide the current one.
    try {
      const previous = readJson(options.previous, 'earlier results')
      const previousErrors = validateResults(previous)
      if (previousErrors.length > 0) {
        throw new Error(`schema mismatch: ${previousErrors[0]}`)
      }
      timings = compareTimings(result, previous)
    } catch (error) {
      previousError = error.message
    }
  }

  let summary = renderSummary(result, { scaling, counters, failures, timings })
  if (previousError) {
    summary += `\nThe earlier result could not be used: ${code(previousError)}\n`
  }
  if (options.summary) {
    appendFileSync(options.summary, summary)
  } else {
    process.stdout.write(summary)
  }
  if (options.report) {
    const report = {
      schemaVersion: 1,
      kind: 'lunapack-cli-benchmark-comparison',
      reportOnly: true,
      results: {
        generatedAt: result.generatedAt,
        finished: result.finished,
        commit: result.environment.commit,
        runtimeIdentifier: result.environment.runtimeIdentifier
      },
      failures,
      scaling,
      counters: counters ?? null,
      timings: timings ?? null
    }
    writeFileSync(options.report, JSON.stringify(report, null, 2) + '\n')
  }
  if (options['write-baseline']) {
    writeFileSync(
      options['write-baseline'],
      JSON.stringify(createCounterBaseline(result), null, 2) + '\n'
    )
  }
}

/**
 * A line for the step log. An error can quote a result file, and with it
 * command output. A GitHub runner reads `::name::` at the start of a line and
 * `##[name]` anywhere in it as a workflow command, so both are taken apart.
 */
export function logLine(text) {
  return String(text)
    .replace(controlCharacters, ' ')
    .replaceAll('##[', '## [')
    .trim()
    .replace(/^::/, ': :')
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    run(process.argv.slice(2))
  } catch (error) {
    console.error(error.message.split(/\r?\n/).map(logLine).join('\n'))
    process.exitCode = 1
  }
}
