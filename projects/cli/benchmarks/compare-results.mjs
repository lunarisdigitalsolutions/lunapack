#!/usr/bin/env node
// Reports on a result file written by scripts/Measure-CliPerformance.ps1: scaling
// of counters across fixture tiers, counters against the committed baseline, and
// timings against an earlier run. Everything here is report-only. Findings never
// change the exit code; only unreadable or invalid input does.

import { appendFileSync, readFileSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { validate } from './schema-validator.mjs'

export const resultSchema = JSON.parse(
  readFileSync(new URL('./results.schema.json', import.meta.url), 'utf8')
)

const states = ['cold', 'warm']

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

function completed(result) {
  return result.measurements.filter(
    (measurement) => measurement.status === 'completed'
  )
}

/**
 * Compares each counter of the same operation across fixture tiers. A counter
 * that rises with the number of targets means per-target work, such as one Git
 * fetch per file. The check reads no clock, so runner noise cannot hide it.
 */
export function analyzeScaling(result) {
  const groups = new Map()
  for (const measurement of completed(result)) {
    if (measurement.tier === null) continue
    const key = `${measurement.scenario}/${measurement.operation}`
    groups.set(key, [...(groups.get(key) ?? []), measurement])
  }

  const findings = []
  let checked = 0
  let comparedGroups = 0
  for (const [operation, measurements] of groups) {
    if (measurements.length < 2) continue
    comparedGroups++
    measurements.sort((left, right) => left.tier - right.tier)
    const tiers = measurements.map((measurement) => measurement.tier)
    for (const state of states) {
      if (measurements.some((measurement) => !measurement[state])) continue
      const names = new Set(
        measurements.flatMap((measurement) =>
          Object.keys(measurement[state].counters.values)
        )
      )
      for (const counter of [...names].sort()) {
        const values = measurements.map(
          (measurement) => measurement[state].counters.values[counter] ?? 0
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
          trend: rising ? 'grows' : 'varies',
          perTarget:
            (values.at(-1) - values[0]) / (tiers.at(-1) - tiers[0] || 1)
        })
      }
    }
  }
  return { groups: comparedGroups, checked, findings }
}

function baselineCounters(group) {
  return Object.fromEntries(
    Object.entries(group.counters.values)
      .filter(([name]) => isBaselineCounter(name))
      .sort(([left], [right]) => (left < right ? -1 : 1))
  )
}

/** The committed counter baseline for a result file. */
export function createCounterBaseline(result) {
  const counters = {}
  for (const measurement of completed(result)) {
    const entry = {}
    for (const state of states) {
      if (measurement[state])
        entry[state] = baselineCounters(measurement[state])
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

/** Exact comparison of the baseline counters. Differences are reported, never gated. */
export function compareCounters(result, baseline) {
  if (
    baseline?.schemaVersion !== 1 ||
    baseline.kind !== 'lunapack-cli-benchmark-counter-baseline'
  ) {
    throw new Error('The counter baseline is not a version 1 baseline file.')
  }

  const differences = []
  const unstable = []
  const unbaselined = []
  let compared = 0
  const measured = new Map(
    completed(result).map((measurement) => [measurement.id, measurement])
  )
  for (const measurement of measured.values()) {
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
      const current = baselineCounters(measurement[state])
      const names = new Set([
        ...Object.keys(current),
        ...Object.keys(expected[state])
      ])
      for (const counter of [...names].sort()) {
        const was = expected[state][counter] ?? 0
        const now = current[counter] ?? 0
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

  const sharedFixtures = Object.keys(baseline.fixtures ?? {}).filter(
    (name) => name in result.fixtures.components
  )
  return {
    compared,
    notMeasured: Object.keys(baseline.counters).filter(
      (id) => !measured.has(id)
    ),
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
      completed(previous).map((measurement) => [measurement.id, measurement])
    )
    for (const measurement of completed(result)) {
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
  const values = states.map(
    (state) => measurement[state]?.counters.values[name] ?? 0
  )
  return values[0] === values[1]
    ? `${values[0]}`
    : `${values[0]} / ${values[1]}`
}

function table(header, alignment, rows) {
  return [
    `| ${header.join(' | ')} |`,
    `| ${alignment.join(' | ')} |`,
    ...rows.map((row) => `| ${row.join(' | ')} |`)
  ]
}

/** Markdown for the job summary. */
export function renderSummary(result, { scaling, counters, timings } = {}) {
  const { environment, configuration, metrics } = result
  const lines = [
    `### Luna CLI benchmarks (${environment.runtimeIdentifier}), report only`,
    '',
    `Luna ${environment.lunaVersion}, Git ${environment.gitVersion}, Zot ${environment.zotVersion ?? 'not used'}, ` +
      `${environment.processorCount} processors, ${environment.osDescription}` +
      (environment.runner.image
        ? `, image ${environment.runner.image} ${environment.runner.imageVersion ?? ''}`.trimEnd()
        : '') +
      '.',
    '',
    `Tiers ${configuration.tiers.join(', ')}; ${configuration.coldSamples} cold and ${configuration.warmSamples} warm samples per operation; ` +
      `${configuration.ociTags} OCI tags; fixtures \`${result.fixtures.digest.slice(0, 19)}\`; ` +
      `${result.totalSeconds.toFixed(0)} s in total.`,
    ''
  ]
  const skipped = result.measurements.filter(
    (measurement) => measurement.status === 'skipped'
  ).length
  if (skipped > 0) {
    lines.push(
      `${skipped} operations were skipped because the time budget of ${configuration.timeBudgetSeconds} s was used up.`,
      ''
    )
  }
  for (const [name, metric] of Object.entries(metrics)) {
    if (!metric.available) {
      lines.push(`Metric \`${name}\` is unavailable: ${metric.reason}.`, '')
    }
  }
  if (metrics.peakMemory.available) {
    lines.push(`Peak memory scope: ${metrics.peakMemory.scope}.`, '')
  }

  lines.push(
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
        measurement.status === 'completed'
          ? [
              `\`${measurement.id}\``,
              seconds(measurement.cold?.wallSeconds.median),
              seconds(measurement.warm?.wallSeconds.median),
              seconds(measurement.warm?.wallSeconds.mad),
              percent(measurement.warm?.wallSeconds.cv),
              `${measurement.cold?.wallSeconds.n ?? 0} + ${measurement.warm?.wallSeconds.n ?? 0}`,
              mebibytes(measurement.warm?.peakMemoryBytes),
              counterPair(measurement, 'git.processes.total'),
              counterPair(measurement, 'git.command.fetch'),
              counterPair(measurement, 'oci.requests.total')
            ]
          : [
              `\`${measurement.id}\``,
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
    'Counter cells show one number when cold and warm agree, otherwise cold / warm.',
    ''
  )

  if (result.failures.length > 0) {
    lines.push('#### Failed operations', '')
    for (const failure of result.failures) {
      const message = failure.message.split('\n')[0].slice(0, 300)
      lines.push(`- \`${failure.measurement ?? 'harness'}\`: ${message}`)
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
          'A counter that grows with the number of targets points to per-target work.',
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
            `\`${finding.operation}\``,
            finding.state,
            `\`${finding.counter}\``,
            finding.tiers.join(', '),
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
      `${counters.compared} operations compared; ${counters.differences.length} counters differ; ` +
        `${counters.notMeasured.length} baseline operations not measured in this run; ` +
        `${counters.unbaselined.length} operations without a baseline.`,
      ''
    )
    if (counters.fixtures.differing.length > 0) {
      lines.push(
        `Fixture content differs from the baseline for: ${counters.fixtures.differing.join(', ')}.`,
        ''
      )
    }
    if (counters.differences.length > 0) {
      lines.push(
        ...table(
          ['Operation', 'State', 'Counter', 'Baseline', 'Current'],
          ['---', '---', '---', '---:', '---:'],
          counters.differences.map((difference) => [
            `\`${difference.measurement}\``,
            difference.state,
            `\`${difference.counter}\``,
            `${difference.baseline}`,
            `${difference.current}`
          ])
        ),
        ''
      )
    }
    for (const entry of counters.unstable) {
      lines.push(
        `- \`${entry.measurement}\` (${entry.state}) differs between samples: ${entry.counters.join(', ')}`
      )
    }
    if (counters.unstable.length > 0) lines.push('')
  }

  lines.push('#### Timings and memory against an earlier run', '')
  if (!timings) {
    lines.push('No earlier result was available, so there is no baseline.', '')
  } else {
    lines.push(
      `Earlier run: Luna ${timings.previous.lunaVersion}, commit ${timings.previous.commit ?? 'unknown'}, ${timings.previous.generatedAt}.`,
      ''
    )
    for (const note of timings.notes) lines.push(`- ${note}`)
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
            `\`${row.measurement}\``,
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
        '[--previous <file>] [--summary <file>] [--report <file>] [--write-baseline <file>]'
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

  const scaling = analyzeScaling(result)
  const counters = options['baseline-counters']
    ? compareCounters(
        result,
        readJson(options['baseline-counters'], 'counter baseline')
      )
    : undefined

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

  let summary = renderSummary(result, { scaling, counters, timings })
  if (previousError) {
    summary += `\nThe earlier result could not be used: ${previousError}\n`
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
        commit: result.environment.commit,
        runtimeIdentifier: result.environment.runtimeIdentifier,
        failures: result.failures.length
      },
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

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    run(process.argv.slice(2))
  } catch (error) {
    console.error(error.message)
    process.exitCode = 1
  }
}
