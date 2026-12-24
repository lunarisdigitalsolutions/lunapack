import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  chmodSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import test from 'node:test'
import {
  analyzeFailures,
  analyzeScaling,
  code,
  compareCounters,
  compareTimings,
  createCounterBaseline,
  failureLine,
  isBaselineCounter,
  logLine,
  plain,
  readExpectedFailures,
  renderSummary,
  resultSchema,
  validateResults
} from '../../benchmarks/compare-results.mjs'
import {
  supportedKeywords,
  validate
} from '../../benchmarks/schema-validator.mjs'

const harness = resolve('scripts/Measure-CliPerformance.ps1')
const comparator = resolve('projects/cli/benchmarks/compare-results.mjs')
const baselinePath = 'projects/cli/benchmarks/baseline-counters.json'
const testData = resolve('projects/cli/benchmarks/testdata')
// A hung process must fail the case instead of blocking the run.
const processTimeout = 180_000

function runHarness(...argumentsList) {
  const result = spawnSync(
    'pwsh',
    ['-NoLogo', '-NoProfile', '-NonInteractive', '-File', harness].concat(
      argumentsList
    ),
    { encoding: 'utf8', timeout: processTimeout }
  )
  assert.equal(result.error, undefined, `pwsh failed: ${result.error}`)
  return result
}

function runComparator(...argumentsList) {
  const result = spawnSync(process.execPath, [comparator, ...argumentsList], {
    encoding: 'utf8',
    timeout: processTimeout
  })
  assert.equal(result.error, undefined, `node failed: ${result.error}`)
  return result
}

function withTemporaryDirectory(action) {
  const directory = mkdtempSync(join(tmpdir(), 'luna-benchmark-test-'))
  try {
    return action(directory)
  } finally {
    rmSync(directory, {
      recursive: true,
      force: true,
      maxRetries: 5,
      retryDelay: 200
    })
  }
}

function median(values) {
  if (values.length === 0) return null
  const sorted = [...values].sort((left, right) => left - right)
  const middle = Math.floor(sorted.length / 2)
  return sorted.length % 2 === 1
    ? sorted[middle]
    : (sorted[middle - 1] + sorted[middle]) / 2
}

/** The statistics the harness records, computed again to cross-check it. */
function summarize(values) {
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
function sampleGroup(values, counters, peakMemory = 30_000_000) {
  return {
    wallSeconds: summarize(values),
    peakMemoryBytes: summarize(values.map(() => peakMemory)),
    counters: { stable: true, values: counters, unstable: {} }
  }
}

function measurement({
  scenario = 'git-external',
  operation = 'install',
  tier = 10,
  provider = 'git',
  cold = [3],
  warm = [2.9, 3.0, 3.1, 2.95, 3.05],
  counters = { 'git.command.fetch': 2, 'git.processes.total': 28 }
} = {}) {
  return {
    id:
      tier === null
        ? `${scenario}/${operation}`
        : `${scenario}/t${tier}/${operation}`,
    scenario,
    provider,
    operation,
    tier,
    arguments: [operation],
    status: 'completed',
    harnessSeconds: 20,
    budgetStop: null,
    cold: sampleGroup(cold, counters),
    warm: sampleGroup(warm, counters)
  }
}

function createResults(measurements, overrides = {}) {
  const digest = `sha256:${'a'.repeat(64)}`
  return {
    schemaVersion: 1,
    kind: 'lunapack-cli-benchmark',
    generatedAt: '2026-12-24T12:00:00Z',
    finished: true,
    environment: {
      lunaVersion: '1.12.0',
      gitVersion: '2.56.1',
      zotVersion: 'v2.1.23',
      powershellVersion: '7.6.0',
      runtimeIdentifier: 'linux-x64',
      osDescription: 'Ubuntu 24.04',
      osArchitecture: 'X64',
      processorCount: 4,
      commit: 'c'.repeat(40),
      ref: 'refs/heads/main',
      eventName: 'push',
      runId: '1',
      runner: {
        ci: true,
        os: 'Linux',
        architecture: 'X64',
        environment: 'github-hosted',
        image: 'ubuntu24',
        imageVersion: '20261201.1'
      }
    },
    configuration: {
      tiers: [10, 100, 1000],
      warmSamples: 5,
      ociTags: 25,
      scenarios: ['git-external'],
      timeBudgetSeconds: 0,
      commandTimeoutSeconds: 600
    },
    fixtures: {
      digest,
      components: { 'git-external-10': digest },
      gitCommits: { 'git-external-10': 'b'.repeat(40) }
    },
    metrics: {
      wallTime: {
        available: true,
        unit: 'seconds',
        method: 'Stopwatch',
        reason: null
      },
      peakMemory: {
        available: true,
        unit: 'bytes',
        scope: 'largest-process-in-tree',
        method: '/usr/bin/time -v',
        reason: null
      },
      gitProcesses: {
        available: true,
        method: 'GIT_TRACE2_EVENT',
        reason: null
      },
      ociRequests: { available: false, method: null, reason: 'not selected' }
    },
    totalSeconds: 120,
    measurements,
    failures: [],
    ...overrides
  }
}

/** Turns a measurement into one whose cold or setup command failed. */
function fail(
  results,
  id,
  {
    state = 'cold',
    counters = null,
    timedOut = false,
    message = 'error: x'
  } = {}
) {
  const failed = results.measurements.find((item) => item.id === id)
  failed.status = timedOut ? 'timed-out' : 'failed'
  failed.cold = null
  failed.warm = null
  results.failures.push({
    measurement: id,
    state,
    exitCode: timedOut ? null : 1,
    timedOut,
    message,
    counters
  })
  return results
}

// The number of Git fetches for each tier before and after the fix for #142.
// Wall times are deliberately misleading: the batched run is slower at the
// smallest tier and the per-file run looks flat.
function externalInstall({ perFile }) {
  return [10, 100, 1000].map((tier, index) =>
    measurement({
      tier,
      cold: [perFile ? 3 : [9, 3, 4][index]],
      warm: perFile
        ? [3.0, 3.4, 2.6, 3.1, 2.9]
        : [
            [9, 2, 8, 3, 7],
            [3, 3.2, 2.8, 3.1, 2.9],
            [4, 1, 6, 2, 5]
          ][index],
      counters: {
        'git.command.fetch': perFile ? tier + 1 : 2,
        'git.command.ls-tree': 3,
        'git.processes.total': perFile ? 2 * tier + 28 : 28
      }
    })
  )
}

test('benchmark harness self-test covers statistics, parsers and fixtures', () => {
  const result = runHarness('-SelfTest')

  assert.equal(result.status, 0, result.stderr + result.stdout)
  assert.match(result.stdout, /CLI benchmark self-test passed\./)
})

test('trace2 parser counts recorded Git processes by depth and command', () => {
  const result = runHarness('-ParseTrace2Directory', join(testData, 'trace2'))

  assert.equal(result.status, 0, result.stderr)
  assert.deepEqual(JSON.parse(result.stdout), {
    'git.command.checkout': 1,
    'git.command.fetch': 1,
    'git.command.index-pack': 1,
    'git.command.ls-remote': 1,
    'git.command.ls-tree': 1,
    'git.command.pack-objects': 1,
    'git.command.upload-pack': 2,
    'git.direct.checkout': 1,
    'git.direct.fetch': 1,
    'git.direct.ls-remote': 1,
    'git.direct.ls-tree': 1,
    'git.processes.direct': 4,
    'git.processes.total': 8,
    'git.provider.requests': 2
  })
})

test('registry log parser counts recorded requests by method, route and status', () => {
  const result = runHarness(
    '-ParseRegistryLog',
    join(testData, 'zot-registry.jsonl')
  )

  assert.equal(result.status, 0, result.stderr)
  // The marker request the harness sends itself and non-request lines are left out.
  assert.deepEqual(JSON.parse(result.stdout), {
    'oci.GET.blobs': 2,
    'oci.GET.catalog': 1,
    'oci.GET.manifests': 3,
    'oci.GET.tags': 1,
    'oci.POST.uploads': 1,
    'oci.PUT.manifests': 1,
    'oci.PUT.uploads': 1,
    'oci.requests.total': 10,
    'oci.status.200': 7,
    'oci.status.201': 2,
    'oci.status.202': 1
  })
})

test('fixtures are identical between runs and match the committed baseline', () => {
  withTemporaryDirectory((directory) => {
    const identities = ['first', 'second'].map((name) => {
      const result = runHarness(
        '-FixtureOnly',
        '-Workspace',
        join(directory, name),
        '-Tiers',
        '10',
        '-OciTags',
        '25'
      )
      assert.equal(result.status, 0, result.stderr + result.stdout)
      return JSON.parse(result.stdout)
    })
    const baseline = JSON.parse(readFileSync(baselinePath, 'utf8'))
    // pwsh -File would pass "10,100" as one value.
    const twoTiers = spawnSync(
      'pwsh',
      [
        '-NoLogo',
        '-NoProfile',
        '-NonInteractive',
        '-Command',
        `& '${harness}' -FixtureOnly -Workspace '${join(directory, 'third')}' -Tiers 10,100 -OciTags 25`
      ],
      { encoding: 'utf8', timeout: processTimeout }
    )
    assert.equal(twoTiers.status, 0, twoTiers.stderr + twoTiers.stdout)
    const wider = JSON.parse(twoTiers.stdout)

    assert.deepEqual(identities[0], identities[1])
    assert.match(identities[0].digest, /^sha256:[0-9a-f]{64}$/)
    // Fixed author, dates and line endings make the commit id depend on content
    // only, so it is the same on every operating system.
    assert.equal(
      identities[0].gitCommits['git-external-10'],
      '1b0ed625d143c96159329bd4ffdd5eaf766f0c96'
    )
    // Every component is per tier, so a run with other tiers compares the
    // shared ones instead of reporting a difference.
    assert.deepEqual(Object.keys(identities[0].components).sort(), [
      'composite',
      'external-catalog-10',
      'git-catalog-10',
      'git-external-10',
      'local-catalog-10',
      'oci-tags'
    ])
    for (const [name, digest] of Object.entries(identities[0].components)) {
      assert.equal(digest, baseline.fixtures[name], name)
      assert.equal(digest, wider.components[name], name)
    }
    assert.notEqual(identities[0].digest, wider.digest)
  })
})

test('statistics agree with the values the harness self-test asserts', () => {
  const statistics = summarize([4, 1, 3, 2, 100])

  assert.equal(statistics.n, 5)
  assert.equal(statistics.min, 1)
  assert.equal(statistics.max, 100)
  assert.equal(statistics.mean, 22)
  assert.equal(statistics.median, 3)
  assert.equal(statistics.mad, 1)
  assert.equal(Number(statistics.cv.toFixed(6)), 1.982621)
  assert.equal(summarize([1, 2, 3, 10]).median, 2.5)
  assert.equal(summarize([1, 2, 3, 10]).mad, 1)
  assert.equal(summarize([7]).cv, null)
  assert.equal(summarize([7]).mad, 0)
  assert.equal(summarize([]), null)
})

test('result schema accepts harness output and rejects malformed results', () => {
  const results = createResults(externalInstall({ perFile: false }))
  assert.deepEqual(validateResults(results), [])

  assert.match(
    validateResults({ ...results, schemaVersion: 2 }).join('\n'),
    /\$\.schemaVersion: must be 1/
  )
  assert.match(
    validateResults({ ...results, unexpected: true }).join('\n'),
    /has unexpected "unexpected"/
  )
  const { environment, ...withoutEnvironment } = results
  assert.match(
    validateResults(withoutEnvironment).join('\n'),
    /is missing "environment"/
  )
  const negative = structuredClone(results)
  negative.measurements[0].warm.counters.values['git.command.fetch'] = -1
  assert.match(validateResults(negative).join('\n'), /must be at least 0/)
  const fractional = structuredClone(results)
  fractional.measurements[0].warm.counters.values['git.command.fetch'] = 1.5
  assert.match(validateResults(fractional).join('\n'), /must be integer/)
  const failed = fail(structuredClone(results), results.measurements[0].id, {
    counters: { 'git.command.fetch': 11 }
  })
  assert.deepEqual(validateResults(failed), [])
  failed.failures[0].state = 'later'
  assert.match(validateResults(failed).join('\n'), /state: must be one of/)
  const partial = structuredClone(results)
  partial.finished = false
  partial.measurements[0].status = 'partial'
  partial.measurements[0].warm = null
  assert.deepEqual(validateResults(partial), [])
  assert.ok(environment)
})

test('result schema uses only keywords the validator enforces', () => {
  const annotations = new Set([
    '$schema',
    '$id',
    '$defs',
    'title',
    'description'
  ])
  const used = new Set()
  const visit = (schema) => {
    if (schema === null || typeof schema !== 'object') return
    for (const [keyword, value] of Object.entries(schema)) {
      if (annotations.has(keyword)) {
        if (keyword === '$defs') Object.values(value).forEach(visit)
        continue
      }
      used.add(keyword)
      if (keyword === 'properties') Object.values(value).forEach(visit)
      if (keyword === 'items' || keyword === 'additionalProperties')
        visit(value)
      if (keyword === 'anyOf') value.forEach(visit)
    }
  }
  visit(resultSchema)

  assert.deepEqual(
    [...used].filter((keyword) => !supportedKeywords.includes(keyword)),
    []
  )
  // The check itself must notice a keyword the validator would skip.
  used.clear()
  visit({ type: 'object', properties: { a: { maxLength: 3 } } })
  assert.ok(used.has('maxLength') && !supportedKeywords.includes('maxLength'))
})

test('schema validator rejects unresolved references', () => {
  assert.throws(
    () => validate({}, { $ref: '#/$defs/missing' }),
    /Unresolved schema reference/
  )
})

test('scaling report stays quiet when counters are constant despite timing noise', () => {
  const scaling = analyzeScaling(
    createResults(externalInstall({ perFile: false }))
  )

  assert.equal(scaling.groups, 1)
  assert.equal(scaling.checked, 6)
  assert.deepEqual(scaling.findings, [])
})

test('scaling report finds per-file fetches without reading any timing', () => {
  const results = createResults(externalInstall({ perFile: true }))
  const scaling = analyzeScaling(results)

  const fetches = scaling.findings.filter(
    (finding) => finding.counter === 'git.command.fetch'
  )
  assert.equal(fetches.length, 2)
  for (const finding of fetches) {
    assert.deepEqual(finding.tiers, [10, 100, 1000])
    assert.deepEqual(finding.values, [11, 101, 1001])
    assert.equal(finding.trend, 'grows')
    assert.equal(finding.perTarget, 1)
  }
  assert.ok(
    scaling.findings.every(
      (finding) => finding.counter !== 'git.command.ls-tree'
    )
  )

  // Replacing every wall time leaves the findings unchanged.
  const retimed = structuredClone(results)
  for (const item of retimed.measurements) {
    item.cold.wallSeconds = summarize([0.001])
    item.warm.wallSeconds = summarize([0.001, 0.001, 0.001])
  }
  assert.deepEqual(analyzeScaling(retimed), scaling)
})

test('scaling report ignores untiered, single-tier and counterless failed operations', () => {
  const measurements = externalInstall({ perFile: true })
  measurements.push(
    measurement({ scenario: 'startup', operation: 'version', tier: null })
  )
  const results = createResults(measurements)
  fail(results, 'git-external/t100/install', { state: 'setup' })
  fail(results, 'git-external/t1000/install', { state: 'setup' })

  assert.deepEqual(analyzeScaling(results), {
    groups: 0,
    checked: 0,
    findings: []
  })
})

test('scaling report counts the fetches of commands that failed', () => {
  // A per-file fetch that makes the larger tiers fail or time out must not
  // disappear with them: the failed command still left its trace files.
  const results = createResults(externalInstall({ perFile: true }))
  fail(results, 'git-external/t100/install', {
    counters: { 'git.command.fetch': 101, 'git.processes.total': 228 }
  })
  fail(results, 'git-external/t1000/install', {
    timedOut: true,
    counters: { 'git.command.fetch': 640, 'git.processes.total': 1300 }
  })

  const fetches = analyzeScaling(results).findings.filter(
    (finding) => finding.counter === 'git.command.fetch'
  )

  assert.equal(fetches.length, 1)
  assert.equal(fetches[0].state, 'cold')
  assert.deepEqual(fetches[0].tiers, [10, 100, 1000])
  assert.deepEqual(fetches[0].values, [11, 101, 640])
  assert.deepEqual(fetches[0].failedTiers, [100, 1000])
  assert.equal(fetches[0].trend, 'grows')
})

test('failure analysis separates new failures from expected ones', () => {
  const baseline = createCounterBaseline(
    createResults(externalInstall({ perFile: false }))
  )
  const expected = [
    {
      measurement: 'git-external/t1000/install',
      reason: 'Known CLI defect.',
      match: 'error: x',
      issue: null
    },
    {
      measurement: 'git-external/t10/install',
      reason: 'Fixed since.',
      match: 'error: x'
    }
  ]
  const results = createResults(externalInstall({ perFile: false }))
  fail(results, 'git-external/t100/install', {
    message:
      "cold sample exited with code 1: Installing pack 'bench-external-100'.\r\nerror: Git exited with code 128: Check the Git source URL, repository access, \r\nand host availability.",
    counters: {
      'git.command.fetch': 57,
      'git.command.index-pack': 57,
      'git.processes.direct': 20
    }
  })
  fail(results, 'git-external/t1000/install')
  results.failures.push({
    measurement: null,
    state: 'harness',
    exitCode: null,
    timedOut: false,
    message: 'The OCI registry did not start.',
    counters: null
  })

  const failures = analyzeFailures(results, expected, baseline)

  assert.deepEqual(failures.unexpected, [
    {
      measurement: 'git-external/t100/install',
      state: 'cold',
      exitCode: 1,
      timedOut: false,
      message:
        'error: Git exited with code 128: Check the Git source URL, repository access, and host availability.',
      inBaseline: true,
      counters: {
        'git.command.fetch': 57,
        'git.command.index-pack': 57,
        'git.processes.direct': 20
      },
      // Only baseline counters, and only those above the baseline.
      aboveBaseline: [
        { counter: 'git.command.fetch', baseline: 2, atFailure: 57 },
        { counter: 'git.processes.direct', baseline: 0, atFailure: 20 }
      ]
    }
  ])
  assert.deepEqual(failures.expected, [
    {
      measurement: 'git-external/t1000/install',
      reason: 'Known CLI defect.',
      issue: null
    }
  ])
  assert.deepEqual(failures.noLongerFailing, ['git-external/t10/install'])
  assert.deepEqual(failures.harness, ['The OCI registry did not start.'])
})

test('an expected failure covers only the defect it names', () => {
  const expected = [
    {
      measurement: 'git-external/t1000/install',
      reason: 'Known CLI defect.',
      match: 'enumeration exceeds its 67108864 byte limit'
    }
  ]
  const unexpected = (options) =>
    analyzeFailures(
      fail(
        createResults(externalInstall({ perFile: false })),
        'git-external/t1000/install',
        options
      ),
      expected
    ).unexpected.length

  // Luna wraps the message at the width of the terminal.
  assert.equal(
    unexpected({
      message:
        'error: External source snapshot enumeration\r\nexceeds its 67108864 byte limit (at least 65536 bytes read).'
    }),
    0
  )
  assert.equal(unexpected({ message: 'error: Git exited with code 128' }), 1)
  assert.equal(
    unexpected({
      timedOut: true,
      message: 'enumeration exceeds its 67108864 byte limit'
    }),
    1
  )
})

test('an expected failure without text to match covers nothing and is rejected', () => {
  const results = fail(
    createResults(externalInstall({ perFile: false })),
    'git-external/t1000/install'
  )
  const entry = {
    measurement: 'git-external/t1000/install',
    reason: 'Known CLI defect.'
  }
  const read = (failures) =>
    readExpectedFailures({
      schemaVersion: 1,
      kind: 'lunapack-cli-benchmark-expected-failures',
      failures
    })

  // Even when an entry reaches the analysis unchecked, it must not match.
  for (const match of [undefined, '']) {
    const failures = analyzeFailures(results, [{ ...entry, match }])
    assert.equal(failures.unexpected.length, 1)
    assert.deepEqual(failures.expected, [])
  }
  assert.throws(() => read([entry]), /Expected failure 1 needs text in "match"/)
  assert.throws(
    () =>
      read([
        { ...entry, match: 'x' },
        { ...entry, match: ' \n' }
      ]),
    /Expected failure 2 needs text in "match"/
  )
  assert.throws(
    () => read([{ ...entry, match: 'x', reason: '' }]),
    /needs text in "reason"/
  )
  assert.throws(
    () => read([{ reason: 'r', match: 'x' }]),
    /needs text in "measurement"/
  )
  assert.throws(
    () => read([{ ...entry, match: 'x', issue: 7 }]),
    /needs "issue" to be text or null/
  )
  assert.throws(() => read(['git-external/t10/install']), /is not an object/)
  assert.throws(() => read([null]), /is not an object/)
  assert.equal(read([{ ...entry, match: 'x', issue: null }]).length, 1)

  // The comparison stops on such a file instead of hiding a new failure.
  withTemporaryDirectory((directory) => {
    const resultsPath = join(directory, 'results.json')
    const expectedPath = join(directory, 'expected.json')
    writeFileSync(resultsPath, JSON.stringify(results))
    writeFileSync(
      expectedPath,
      JSON.stringify({
        schemaVersion: 1,
        kind: 'lunapack-cli-benchmark-expected-failures',
        failures: [entry]
      })
    )
    const result = runComparator(
      '--results',
      resultsPath,
      '--expected-failures',
      expectedPath
    )
    assert.equal(result.status, 1)
    assert.match(result.stderr, /Expected failure 1 needs text in "match"/)
  })
})

test('committed expected failures are consistent with the committed baseline', () => {
  const expected = readExpectedFailures(
    JSON.parse(
      readFileSync('projects/cli/benchmarks/expected-failures.json', 'utf8')
    )
  )
  const baseline = JSON.parse(readFileSync(baselinePath, 'utf8'))

  // The operations of the external source listing defect of issue #203 are
  // measured again, so they have counters and are no longer expected to fail.
  for (const measurement of [
    'git-external/t1000/audit',
    'git-external/t1000/install',
    'git-external/t1000/install-dry-run'
  ]) {
    assert.ok(baseline.counters[measurement], measurement)
  }
  // The list may be empty. An entry is checked without an edit to this test.
  for (const entry of expected) {
    // An operation cannot be both expected to fail and have expected counters.
    assert.equal(
      baseline.counters[entry.measurement],
      undefined,
      entry.measurement
    )
  }
})

test('an expected-failures file is read entry by entry', () => {
  const entry = {
    measurement: 'git-external/t1000/install',
    reason: 'Known defect.',
    match: 'exceeds its 67108864 byte limit',
    issue: null
  }

  assert.deepEqual(
    readExpectedFailures({
      schemaVersion: 1,
      kind: 'lunapack-cli-benchmark-expected-failures',
      failures: [entry]
    }),
    [entry]
  )
  assert.throws(
    () => readExpectedFailures({ schemaVersion: 1, failures: [] }),
    /not a version 1 expected-failures file/
  )
})

test('failure line is the error, not the first line of output', () => {
  assert.equal(
    failureLine(
      "Installing pack 'x'.\nerror: Git exited with code 128: Check \nthe URL."
    ),
    'error: Git exited with code 128: Check the URL.'
  )
  assert.equal(failureLine('first\n\nlast line\n'), 'last line')
  assert.equal(failureLine(''), '')
  assert.equal(failureLine(`error: ${'x'.repeat(500)}`).length, 300)
})

test('counter baseline holds only counters that do not depend on the Git build', () => {
  assert.ok(isBaselineCounter('git.direct.ls-tree'))
  assert.ok(isBaselineCounter('git.command.fetch'))
  assert.ok(isBaselineCounter('git.provider.requests'))
  assert.ok(isBaselineCounter('oci.GET.manifests'))
  assert.ok(!isBaselineCounter('git.command.index-pack'))
  assert.ok(!isBaselineCounter('git.processes.total'))

  const baseline = createCounterBaseline(
    createResults(externalInstall({ perFile: false }))
  )
  assert.deepEqual(baseline.counters['git-external/t10/install'], {
    cold: { 'git.command.fetch': 2 },
    warm: { 'git.command.fetch': 2 }
  })
})

test('counter comparison reports an injected regression exactly', () => {
  const baseline = createCounterBaseline(
    createResults(externalInstall({ perFile: false }))
  )
  const unchanged = compareCounters(
    createResults(externalInstall({ perFile: false })),
    baseline
  )
  assert.equal(unchanged.compared, 3)
  assert.deepEqual(unchanged.differences, [])
  assert.deepEqual(unchanged.fixtures, { compared: 1, differing: [] })

  const regressed = compareCounters(
    createResults(externalInstall({ perFile: true })),
    baseline
  )
  assert.deepEqual(
    regressed.differences.map(
      (difference) =>
        `${difference.measurement} ${difference.state} ${difference.counter} ${difference.baseline}->${difference.current}`
    ),
    [
      'git-external/t10/install cold git.command.fetch 2->11',
      'git-external/t10/install warm git.command.fetch 2->11',
      'git-external/t100/install cold git.command.fetch 2->101',
      'git-external/t100/install warm git.command.fetch 2->101',
      'git-external/t1000/install cold git.command.fetch 2->1001',
      'git-external/t1000/install warm git.command.fetch 2->1001'
    ]
  )
})

test('counter comparison separates reduced runs, new operations and unstable counters', () => {
  const baseline = createCounterBaseline(
    createResults(externalInstall({ perFile: false }))
  )
  const measurements = externalInstall({ perFile: false }).slice(0, 1)
  measurements[0].warm.counters.unstable = { 'git.command.fetch': [2, 3] }
  measurements.push(
    measurement({ scenario: 'startup', operation: 'version', tier: null })
  )
  const results = createResults(measurements)
  results.fixtures.components['git-external-10'] = `sha256:${'d'.repeat(64)}`

  results.configuration.tiers = [10]

  const comparison = compareCounters(results, baseline)

  assert.equal(comparison.compared, 1)
  assert.equal(comparison.comparedCounters, 2)
  assert.deepEqual(comparison.failed, [])
  assert.deepEqual(comparison.skipped, [])
  assert.deepEqual(comparison.notInRun, [
    'git-external/t100/install',
    'git-external/t1000/install'
  ])
  assert.deepEqual(comparison.absent, [])
  assert.deepEqual(comparison.unbaselined, ['startup/version'])
  assert.deepEqual(comparison.unstable, [
    {
      measurement: 'git-external/t10/install',
      state: 'warm',
      counters: ['git.command.fetch']
    }
  ])
  assert.deepEqual(comparison.fixtures.differing, ['git-external-10'])
  assert.throws(
    () => compareCounters(results, { schemaVersion: 2 }),
    /not a version 1 baseline/
  )
})

test('counter comparison tells failed, skipped and partly sampled operations apart', () => {
  const baseline = createCounterBaseline(
    createResults(externalInstall({ perFile: false }))
  )
  const results = createResults(externalInstall({ perFile: false }))
  // Out of time after the cold sample: the counters are still compared.
  results.measurements[0].status = 'partial'
  results.measurements[0].warm = null
  results.measurements[0].cold.counters.values['git.command.fetch'] = 3
  fail(results, 'git-external/t100/install')
  results.measurements[2].status = 'skipped'
  results.measurements[2].cold = null
  results.measurements[2].warm = null

  const comparison = compareCounters(results, baseline)

  assert.equal(comparison.compared, 1)
  assert.deepEqual(comparison.differences, [
    {
      measurement: 'git-external/t10/install',
      state: 'cold',
      counter: 'git.command.fetch',
      baseline: 2,
      current: 3
    }
  ])
  assert.deepEqual(comparison.failed, ['git-external/t100/install'])
  assert.deepEqual(comparison.skipped, ['git-external/t1000/install'])
  assert.deepEqual(comparison.notInRun, [])
  assert.deepEqual(comparison.absent, [])
})

test('baseline operations that a configured run no longer contains are a finding', () => {
  const baseline = createCounterBaseline(
    createResults([
      ...externalInstall({ perFile: false }),
      measurement({
        scenario: 'git-catalog',
        operation: 'discover',
        tier: null
      })
    ])
  )
  // The run covers git-external at all three tiers but lost two operations.
  const results = createResults(externalInstall({ perFile: false }).slice(0, 1))
  const options = () => ({
    scaling: analyzeScaling(results),
    counters: compareCounters(results, baseline),
    failures: analyzeFailures(results)
  })

  assert.deepEqual(options().counters.absent, [
    'git-external/t100/install',
    'git-external/t1000/install'
  ])
  // Another scenario is a matter of configuration, not a loss.
  assert.deepEqual(options().counters.notInRun, ['git-catalog/discover'])
  const summary = renderSummary(results, options())
  assert.match(
    summary,
    /#### Findings\n\n- \*\*2 baseline operations are missing from the result\*\* although its tiers and scenarios cover them: `git-external\/t100\/install`, `git-external\/t1000\/install`\./
  )
  assert.match(
    summary,
    /1 are not part of this run's configuration, and 2 are missing although the configuration covers them\./
  )
  assert.doesNotMatch(summary, /\nNone: /)

  // A run reduced to one tier misses nothing.
  results.configuration.tiers = [10]
  assert.deepEqual(options().counters.absent, [])
  assert.match(
    renderSummary(results, options()),
    /#### Findings\n\nNone: no unexpected failure in 1 measured operations; no difference from the counter baseline in 1 compared operations\.\n/
  )
})

test('a report without samples or compared counters does not read as clean', () => {
  const baseline = createCounterBaseline(
    createResults(externalInstall({ perFile: false }))
  )
  const render = (results) =>
    renderSummary(results, {
      scaling: analyzeScaling(results),
      counters: compareCounters(results, baseline),
      failures: analyzeFailures(results)
    })

  // Every operation skipped, as after a budget that ended during the fixtures.
  const skipped = createResults(externalInstall({ perFile: false }))
  for (const item of skipped.measurements) {
    item.status = 'skipped'
    item.cold = null
    item.warm = null
  }
  assert.match(
    render(skipped),
    /#### Findings\n\n- \*\*No operation was measured\.\*\* No operation has a cold sample/
  )
  assert.doesNotMatch(render(skipped), /\nNone: |no difference from/)

  // The harness stopped right after its first write.
  const early = createResults([], { finished: false })
  assert.match(render(early), /- \*\*No operation was measured\.\*\*/)
  // It had not listed its operations yet, which is not the same as losing them.
  assert.doesNotMatch(render(early), /\nNone: |are missing from the result\*\*/)

  // Measured, but nothing the baseline knows.
  const unknown = createResults([
    measurement({ scenario: 'startup', operation: 'version', tier: null })
  ])
  unknown.configuration.scenarios = ['startup']
  assert.match(
    render(unknown),
    /#### Findings\n\n- \*\*No counter was compared with the committed baseline\.\*\*/
  )
  assert.doesNotMatch(render(unknown), /\nNone: |No operation was measured/)

  // Without a baseline nothing is claimed about it.
  assert.match(
    renderSummary(unknown, { failures: analyzeFailures(unknown) }),
    /#### Findings\n\nNone: no unexpected failure in 1 measured operations\.\n/
  )
  const clean = createResults(externalInstall({ perFile: false }))
  assert.match(
    render(clean),
    /None: no unexpected failure in 3 measured operations; no baseline counter that grows with the number of targets; no difference from the counter baseline in 3 compared operations\.\n/
  )
})

test('timing comparison names a change only beyond the noise limits', () => {
  const previous = createResults([
    measurement({ warm: [1.0, 1.02, 0.98, 1.01, 0.99] })
  ])
  const classify = (warm, metric = 'wallSeconds') =>
    compareTimings(createResults([measurement({ warm })]), previous).rows.find(
      (row) => row.state === 'warm' && row.metric === metric
    ).classification

  assert.equal(classify([1.05, 1.06, 1.04, 1.05, 1.05]), 'within-noise')
  assert.equal(classify([1.5, 1.52, 1.48, 1.51, 1.49]), 'higher')
  assert.equal(classify([0.5, 0.52, 0.48, 0.51, 0.49]), 'lower')
  // More than ten percent, but inside three deviations of a noisy run.
  assert.equal(classify([1.2, 0.6, 1.8, 1.25, 0.7]), 'within-noise')
  assert.equal(classify([1.5, 1.5]), 'too-few-samples')
  assert.equal(classify([1, 1, 1], 'peakMemoryBytes'), 'within-noise')

  const cold = compareTimings(previous, previous).rows.find(
    (row) => row.state === 'cold' && row.metric === 'wallSeconds'
  )
  assert.equal(cold.classification, 'too-few-samples')
})

test('timing comparison refuses a different runtime identifier', () => {
  const current = createResults([measurement()])
  const previous = createResults([measurement()])
  previous.environment.runtimeIdentifier = 'win-x64'
  previous.environment.gitVersion = '2.50.0'

  const comparison = compareTimings(current, previous)

  assert.equal(comparison.comparable, false)
  assert.deepEqual(comparison.rows, [])
  assert.match(comparison.notes.join('\n'), /Runtime identifiers differ/)
  assert.match(comparison.notes.join('\n'), /Git differs/)
})

test('summary publishes sample counts, variance and unavailable metrics', () => {
  const results = createResults(externalInstall({ perFile: true }))
  results.metrics.peakMemory = {
    available: false,
    unit: 'bytes',
    scope: null,
    method: null,
    reason: '/usr/bin/time is not installed'
  }
  results.measurements.push(
    measurement({ scenario: 'oci-tags', operation: 'discover', tier: null })
  )
  fail(results, 'oci-tags/discover', {
    message: 'Reading\nerror: boom\nmore',
    counters: { 'oci.requests.total': 7 }
  })
  results.measurements.push({
    ...measurement({ scenario: 'oci-tags', operation: 'install', tier: null }),
    status: 'skipped',
    cold: null,
    warm: null
  })
  results.measurements[0].status = 'partial'
  results.measurements[0].warm = sampleGroup([3, 3.1], {
    'git.command.fetch': 11
  })
  results.configuration.timeBudgetSeconds = 600

  const summary = renderSummary(results, {
    scaling: analyzeScaling(results),
    failures: analyzeFailures(results)
  })

  assert.match(summary, /report only/)
  assert.match(summary, /Warm MAD s \| Warm CV \| Samples/)
  assert.match(
    summary,
    /\| `git-external\/t1000\/install` \| 3\.000 \| 3\.000 \| 0\.100 \| 9\.7% \| 1 \+ 5 \|/
  )
  assert.match(
    summary,
    /Metric `peakMemory` is unavailable: \/usr\/bin\/time is not installed\./
  )
  assert.match(summary, /Metric `ociRequests` is unavailable: not selected\./)
  assert.match(summary, /\| `oci-tags\/discover` \| failed \|/)
  assert.match(summary, /\| `oci-tags\/install` \| skipped \|/)
  assert.match(
    summary,
    /\| `git-external\/t10\/install` \(partial\) \|.*\| 1 \+ 2 \|/
  )
  // Skipped and partly sampled operations are counted apart from failures.
  assert.match(
    summary,
    /The time budget of 600 s ended before every sample was taken: 1 operations were not measured and 1 have fewer than 5 warm samples\./
  )
  assert.match(
    summary,
    /#### Findings\n\n- \*\*1 operations fail that are not expected to\.\*\*/
  )
  assert.match(
    summary,
    /- \*\*Requests or processes grow with the number of targets\*\* in `git-external\/install`\./
  )
  assert.match(
    summary,
    /#### New failures[\s\S]*\| `oci-tags\/discover` \| cold exit code 1 \| no \|  \|  \| 7 \|  \| `error: boom more` \|/
  )
  assert.match(
    summary,
    /`git\.command\.fetch` \| 10, 100, 1000 \| 11, 101, 1001 \| grows \| 1\.000 \|/
  )
  assert.match(
    summary,
    /No earlier result was available, so there is no baseline\./
  )
})

test('comparator exits zero for a regression and writes machine-readable output', () => {
  withTemporaryDirectory((directory) => {
    const resultsPath = join(directory, 'results.json')
    const baselineFile = join(directory, 'baseline.json')
    const previousPath = join(directory, 'previous.json')
    const summaryPath = join(directory, 'summary.md')
    const reportPath = join(directory, 'report.json')
    const fixed = createResults(externalInstall({ perFile: false }))
    writeFileSync(previousPath, JSON.stringify(fixed))
    writeFileSync(
      resultsPath,
      JSON.stringify(createResults(externalInstall({ perFile: true })))
    )
    writeFileSync(summaryPath, 'existing summary\n')

    const baselineRun = runComparator(
      '--results',
      previousPath,
      '--write-baseline',
      baselineFile
    )
    const result = runComparator(
      '--results',
      resultsPath,
      '--baseline-counters',
      baselineFile,
      '--previous',
      previousPath,
      '--summary',
      summaryPath,
      '--report',
      reportPath
    )

    assert.equal(baselineRun.status, 0, baselineRun.stderr)
    assert.equal(result.status, 0, result.stderr)
    const report = JSON.parse(readFileSync(reportPath, 'utf8'))
    assert.equal(report.schemaVersion, 1)
    assert.equal(report.reportOnly, true)
    assert.equal(report.results.finished, true)
    assert.deepEqual(report.failures.unexpected, [])
    assert.equal(report.counters.differences.length, 6)
    assert.ok(report.scaling.findings.length > 0)
    assert.equal(report.timings.comparable, true)
    const summary = readFileSync(summaryPath, 'utf8')
    assert.match(summary, /^existing summary\n/)
    assert.match(summary, /6 counters differ\./)
    assert.match(
      summary,
      /- \*\*6 counters differ from the committed baseline\.\*\*/
    )
  })
})

test('comparator makes a failing baseline operation a named finding', () => {
  withTemporaryDirectory((directory) => {
    const resultsPath = join(directory, 'results.json')
    const baselineFile = join(directory, 'baseline.json')
    const expectedPath = join(directory, 'expected.json')
    const reportPath = join(directory, 'report.json')
    writeFileSync(
      baselineFile,
      JSON.stringify(
        createCounterBaseline(
          createResults(externalInstall({ perFile: false }))
        )
      )
    )
    const results = createResults(externalInstall({ perFile: false }))
    fail(results, 'git-external/t100/install', {
      timedOut: true,
      message:
        'cold sample was stopped after the command timeout of 120 seconds:',
      counters: { 'git.command.fetch': 57, 'git.processes.total': 190 }
    })
    fail(results, 'git-external/t1000/install')
    results.finished = false
    writeFileSync(resultsPath, JSON.stringify(results))
    writeFileSync(
      expectedPath,
      JSON.stringify({
        schemaVersion: 1,
        kind: 'lunapack-cli-benchmark-expected-failures',
        failures: [
          {
            measurement: 'git-external/t1000/install',
            reason: 'Known <defect>.',
            match: 'error: x',
            issue: 'https://example.invalid/issues/1'
          }
        ]
      })
    )

    const result = runComparator(
      '--results',
      resultsPath,
      '--baseline-counters',
      baselineFile,
      '--expected-failures',
      expectedPath,
      '--report',
      reportPath
    )

    assert.equal(result.status, 0, result.stderr)
    const report = JSON.parse(readFileSync(reportPath, 'utf8'))
    assert.deepEqual(
      report.failures.unexpected.map((failure) => failure.measurement),
      ['git-external/t100/install']
    )
    assert.deepEqual(report.counters.failed, [
      'git-external/t100/install',
      'git-external/t1000/install'
    ])
    assert.match(result.stdout, /\*\*The harness did not finish\.\*\*/)
    assert.doesNotMatch(result.stdout, /The time budget of 0 s/)
    assert.match(
      result.stdout,
      /\| `git-external\/t100\/install` \| cold command timed out \| yes \| 57 \| 190 \|  \| `git\.command\.fetch` 2 to 57 \|/
    )
    assert.match(
      result.stdout,
      /#### Expected failures\n\n- `git-external\/t1000\/install`: Known &lt;defect&gt;\. \(https:\/\/example\.invalid\/issues\/1\)/
    )
    assert.match(
      result.stdout,
      /Of the other baseline operations, 2 failed, 0 were skipped for lack of time, 0 are not part/
    )
  })
})

test('summary escapes text that comes from command output and earlier results', () => {
  assert.equal(
    plain(
      'a|b <img src=x onerror=1> [l](u) `c` *e* _f_ #1 @x\u0007\n\u001b[31m&'
    ),
    'a\\|b &lt;img src=x onerror=1&gt; \\[l\\]\\(u\\) \\`c\\` \\*e\\* \\_f\\_ \\#1 \\@x \\[31m&amp;'
  )
  assert.equal(plain(null), '')
  assert.equal(code('a`b|c\r\nd'), '`a b c d`')
  assert.equal(code(''), '` `')

  const results = createResults(externalInstall({ perFile: false }))
  results.environment.osDescription = 'Linux <b>bold</b> | x'
  results.environment.runner.image = '[image](https://example.invalid)'
  fail(results, 'git-external/t10/install', {
    message: 'error: `oops` | <script>alert(1)</script>\u001b[0m'
  })
  const previous = createResults(externalInstall({ perFile: false }))
  previous.environment.lunaVersion = '1.0.0 <details>'
  previous.environment.commit = '**bold**'
  previous.environment.gitVersion = '2.0 | [x](y)'

  const summary = renderSummary(results, {
    failures: analyzeFailures(results),
    timings: compareTimings(results, previous)
  })

  assert.doesNotMatch(summary, /<(b|details)\b/)
  assert.doesNotMatch(summary, /[\u0000-\u0009\u000b-\u001f]/)
  assert.match(summary, /Linux &lt;b&gt;bold&lt;\/b&gt; \\\| x/)
  assert.match(summary, /image \\\[image\\\]\\\(https:\/\/example\.invalid\\\)/)
  assert.match(
    summary,
    /\| `error:  oops    <script>alert\(1\)<\/script> \[0m` \|/
  )
  assert.match(
    summary,
    /Earlier run: Luna 1\.0\.0 &lt;details&gt;, commit \\\*\\\*bold\\\*\\\*,/
  )
  assert.match(
    summary,
    /- Git differs \\\(2\.0 \\\| \\\[x\\\]\\\(y\\\) then, 2\.56\.1 now\\\)\./
  )
})

test('comparator fails only for unusable results, not for an unusable earlier run', () => {
  withTemporaryDirectory((directory) => {
    const resultsPath = join(directory, 'results.json')
    const invalidPath = join(directory, 'invalid.json')
    writeFileSync(
      resultsPath,
      JSON.stringify(createResults(externalInstall({ perFile: false })))
    )
    writeFileSync(invalidPath, JSON.stringify({ schemaVersion: 1 }))

    const invalid = runComparator('--results', invalidPath)
    const missing = runComparator('--results', join(directory, 'absent.json'))
    const badPrevious = runComparator(
      '--results',
      resultsPath,
      '--previous',
      invalidPath
    )
    const unknown = runComparator('--results', resultsPath, '--gate', 'on')

    assert.equal(invalid.status, 1)
    assert.match(invalid.stderr, /do not match schema version 1/)
    assert.equal(missing.status, 1)
    assert.match(missing.stderr, /Unable to read benchmark results/)
    assert.equal(badPrevious.status, 0, badPrevious.stderr)
    assert.match(badPrevious.stdout, /The earlier result could not be used/)
    assert.equal(unknown.status, 1)
    assert.match(unknown.stderr, /Unknown option: --gate/)
  })
})

test('committed counter baseline is constant across the tiers it covers', () => {
  const baseline = JSON.parse(readFileSync(baselinePath, 'utf8'))

  assert.equal(baseline.schemaVersion, 1)
  assert.equal(baseline.kind, 'lunapack-cli-benchmark-counter-baseline')
  for (const operation of [
    'git-external/install-dry-run',
    'git-external/install',
    'git-catalog/install-dry-run',
    'git-catalog/install'
  ]) {
    const [scenario, name] = operation.split('/')
    // A tier the CLI cannot complete has no baseline entry.
    const tiers = [10, 100, 1000]
      .map((tier) => baseline.counters[`${scenario}/t${tier}/${name}`])
      .filter(Boolean)
    assert.ok(tiers.length >= 2, operation)
    for (const tier of tiers) assert.deepEqual(tier, tiers[0], operation)
    assert.ok(tiers[0].cold['git.command.fetch'] > 0, operation)
  }
  for (const [id, entry] of Object.entries(baseline.counters)) {
    for (const counters of Object.values(entry)) {
      assert.ok(Object.keys(counters).every(isBaselineCounter), id)
    }
  }
})

test('CLI verification runs benchmarks after sanity without gating the job', () => {
  const workflow = readFileSync('.github/workflows/cli-verify.yml', 'utf8')
  const buildJob = workflow.slice(workflow.indexOf('  build:'))
  const sanityStep = buildJob.indexOf('- name: Run CLI sanity check')
  const benchmarkStep = buildJob.indexOf('- name: Run CLI benchmarks')
  const step = buildJob.slice(benchmarkStep)

  assert.ok(sanityStep > 0 && benchmarkStep > sanityStep)
  assert.match(step, /^- name: Run CLI benchmarks\n {8}if: >-\n/)
  assert.match(
    step,
    /\(github\.event_name == 'pull_request' && matrix\.runtimeIdentifier == 'linux-x64'\) \|\|\n\s+\(github\.event_name == 'push' && github\.ref == 'refs\/heads\/main'\)/
  )
  assert.match(step, /\n {8}continue-on-error: true\n/)
  assert.match(step, /\n {8}uses: \.\/\.github\/actions\/cli\/benchmark\n/)
  assert.match(
    step,
    /save-baseline: \$\{\{ github\.event_name == 'push' && github\.ref == 'refs\/heads\/main' \}\}/
  )

  // continue-on-error does not cover the job timeout: a job that runs into it
  // is cancelled and blocks the release. The benchmark step must therefore
  // leave the build and sanity steps the 45 minutes the job had without it,
  // and the harness must stop itself well before the step is cut off.
  const action = readFileSync(
    '.github/actions/cli/benchmark/action.yml',
    'utf8'
  )
  const minutes = (text) =>
    Number(/\n\s+timeout-minutes: ([0-9]+)\n/.exec(text)[1])
  const inputDefault = (name) =>
    Number(
      new RegExp(`\\n  ${name}:[\\s\\S]*?default: '([0-9]+)'`).exec(action)[1]
    )
  const jobTimeout = Number(
    /\n {4}timeout-minutes: ([0-9]+)\n/.exec(buildJob)[1]
  )
  const stepTimeout = minutes(step)
  const timeBudget = inputDefault('time-budget-seconds')
  const commandTimeout = inputDefault('command-timeout-seconds')

  assert.ok(jobTimeout - stepTimeout >= 45, `${jobTimeout} - ${stepTimeout}`)
  assert.ok(stepTimeout <= 15, `${stepTimeout}`)
  assert.ok(
    stepTimeout * 60 - timeBudget >= 180,
    `${stepTimeout}, ${timeBudget}`
  )
  assert.ok(timeBudget > 0 && commandTimeout > 0)
  // A hung command must end by its own timeout, not by the budget, to be
  // reported as a failure, and must leave time for the other operations.
  assert.ok(
    commandTimeout * 2 <= timeBudget,
    `${commandTimeout}, ${timeBudget}`
  )
})

test('benchmark action publishes results and stays report-only', () => {
  const action = readFileSync(
    '.github/actions/cli/benchmark/action.yml',
    'utf8'
  )
  const steps = action.slice(action.indexOf('  steps:'))

  for (const uses of steps.matchAll(/uses: (\S+)/g)) {
    assert.match(uses[1], /^actions\/[a-z-]+(\/[a-z]+)?@[0-9a-f]{40}$/)
  }
  assert.match(
    steps,
    /uses: actions\/cache\/restore@[0-9a-f]{40} # v[0-9.]+\n\s+with:\n\s+path: \$\{\{ runner\.temp \}\}\/luna-benchmark-baseline\n\s+key: cli-benchmark-\$\{\{ inputs\.runtime-identifier \}\}-\$\{\{ github\.run_id \}\}-\$\{\{ github\.run_attempt \}\}\n\s+restore-keys: \|\n\s+cli-benchmark-\$\{\{ inputs\.runtime-identifier \}\}-\n/
  )
  assert.match(
    steps,
    /- name: Report benchmark results\n\s+id: report\n\s+if: \$\{\{ always\(\) \}\}/
  )
  assert.match(steps, /'--summary', \$env:GITHUB_STEP_SUMMARY/)
  assert.match(steps, /'--baseline-counters', \$env:BASELINE_COUNTERS/)
  assert.match(
    steps,
    /- name: Upload benchmark results\n\s+if: \$\{\{ always\(\) \}\}\n\s+uses: actions\/upload-artifact@[0-9a-f]{40} # v[0-9.]+\n\s+with:\n\s+name: cli-benchmark-\$\{\{ inputs\.runtime-identifier \}\}\n/
  )
  // Only a complete run on the default branch becomes the next timing baseline.
  assert.match(
    steps,
    /if: \$\{\{ inputs\.save-baseline == 'true' && steps\.measure\.outcome == 'success' && steps\.report\.outputs\.has-result == 'true' \}\}/
  )
  assert.match(
    steps,
    /- name: Save the timing baseline\n\s+if: \$\{\{ steps\.baseline\.outcome == 'success' \}\}\n\s+uses: actions\/cache\/save@/
  )
  assert.match(
    steps,
    /- name: Ensure benchmark fixture cleanup\n\s+if: \$\{\{ always\(\) \}\}/
  )
  assert.match(steps, /-TimeBudgetSeconds \(\[int\]\$env:TIME_BUDGET_SECONDS\)/)
  assert.match(
    steps,
    /-CommandTimeoutSeconds \(\[int\]\$env:COMMAND_TIMEOUT_SECONDS\)/
  )
  // Without the result path nothing is written while the run progresses.
  assert.match(steps, /-ResultPath \$env:RESULT_PATH/)
})

test('harness stops a hung command and still writes a result', () => {
  withTemporaryDirectory((directory) => {
    // Answers --version and hangs on everything else, like a blocked prompt.
    const windows = process.platform === 'win32'
    const fake = join(directory, windows ? 'luna.cmd' : 'luna')
    writeFileSync(
      fake,
      windows
        ? '@echo off\r\nif "%~1"=="--version" (echo luna 0.0.0-hang& exit /b 0)\r\nping -n 600 127.0.0.1 >nul\r\n'
        : '#!/bin/sh\nif [ "$1" = "--version" ]; then echo "luna 0.0.0-hang"; exit 0; fi\nsleep 600\n'
    )
    if (!windows) chmodSync(fake, 0o755)
    const resultPath = join(directory, 'result.json')
    const workspace = join(directory, 'w')
    const started = Date.now()

    const result = runHarness(
      '-LunaPath',
      fake,
      '-Workspace',
      workspace,
      '-Tiers',
      '10',
      '-Scenarios',
      'composite',
      '-Samples',
      '1',
      '-CommandTimeoutSeconds',
      '2',
      '-ResultPath',
      resultPath
    )

    // Four operations, each stopped in its first setup command.
    assert.equal(result.status, 0, result.stderr + result.stdout)
    assert.ok(Date.now() - started < 90_000)
    const results = JSON.parse(readFileSync(resultPath, 'utf8'))
    assert.deepEqual(validateResults(results), [])
    assert.equal(results.finished, true)
    assert.equal(results.environment.lunaVersion, 'luna 0.0.0-hang')
    assert.deepEqual(
      results.measurements.map((item) => item.status),
      ['timed-out', 'timed-out', 'timed-out', 'timed-out']
    )
    for (const failure of results.failures) {
      assert.equal(failure.state, 'setup')
      assert.equal(failure.timedOut, true)
      assert.match(
        failure.message,
        /was stopped after the command timeout of 2 seconds/
      )
    }
    assert.equal(analyzeFailures(results).unexpected.length, 4)

    // The ssh stand-in only serves the fixture repositories.
    const standIn = spawnSync(
      'sh',
      [join(workspace, 'loopback-ssh.sh'), 'host', "git-upload-pack '/../x'"],
      { encoding: 'utf8', timeout: processTimeout }
    )
    if (standIn.error?.code !== 'ENOENT') {
      assert.equal(standIn.status, 64, standIn.stderr)
      assert.match(standIn.stderr, /unexpected command/)
    }
  })
})

test('harness survives result writes that fail and reports the last one', () => {
  withTemporaryDirectory((directory) => {
    const windows = process.platform === 'win32'
    const fake = join(directory, windows ? 'luna.cmd' : 'luna')
    writeFileSync(
      fake,
      windows
        ? '@echo luna 0.0.0-fake\r\n'
        : '#!/bin/sh\necho "luna 0.0.0-fake"\n'
    )
    if (!windows) chmodSync(fake, 0o755)
    // A directory in place of the result file makes every write fail.
    const resultPath = join(directory, 'result.json')
    mkdirSync(resultPath)

    const result = runHarness(
      '-LunaPath',
      fake,
      '-Workspace',
      join(directory, 'w'),
      '-Scenarios',
      'startup',
      '-Samples',
      '1',
      '-ResultPath',
      resultPath
    )

    const log = result.stdout + result.stderr
    // Writes during the run are skipped; the run itself goes on to its end.
    assert.match(log, /Skipped one write of the benchmark result/)
    assert.match(log, /1 operations in [0-9.]+s: 1 completed/)
    assert.equal(result.status, 1, log)
    assert.match(log, /Unable to write the benchmark result to /)
  })
})

test('harness notes the command that the time budget stopped', () => {
  withTemporaryDirectory((directory) => {
    // Hangs on everything but --version. With a command timeout above the
    // budget, the budget ends the first setup command.
    const windows = process.platform === 'win32'
    const fake = join(directory, windows ? 'luna.cmd' : 'luna')
    writeFileSync(
      fake,
      windows
        ? '@echo off\r\nif "%~1"=="--version" (echo luna 0.0.0-hang& exit /b 0)\r\nping -n 600 127.0.0.1 >nul\r\n'
        : '#!/bin/sh\nif [ "$1" = "--version" ]; then echo "luna 0.0.0-hang"; exit 0; fi\nsleep 600\n'
    )
    if (!windows) chmodSync(fake, 0o755)
    const resultPath = join(directory, 'result.json')

    const result = runHarness(
      '-LunaPath',
      fake,
      '-Workspace',
      join(directory, 'w'),
      '-Tiers',
      '10',
      '-Scenarios',
      'composite',
      '-Samples',
      '1',
      '-TimeBudgetSeconds',
      '15',
      '-CommandTimeoutSeconds',
      '120',
      '-ResultPath',
      resultPath
    )

    assert.equal(result.status, 0, result.stderr + result.stdout)
    assert.match(
      result.stdout,
      /\[composite\/discover\] setup command stopped by the time budget after [0-9]+s\./
    )
    assert.match(result.stdout, /4 skipped; 1 stopped by the time budget/)
    const results = JSON.parse(readFileSync(resultPath, 'utf8'))
    assert.deepEqual(validateResults(results), [])
    // Not a failure and not timed out, but not silent either.
    assert.deepEqual(results.failures, [])
    assert.deepEqual(
      results.measurements.map((item) => item.status),
      ['skipped', 'skipped', 'skipped', 'skipped']
    )
    const [stopped, ...others] = results.measurements
    assert.equal(stopped.id, 'composite/discover')
    assert.equal(stopped.budgetStop.state, 'setup')
    assert.ok(
      stopped.budgetStop.seconds > 0 && stopped.budgetStop.seconds <= 15,
      `${stopped.budgetStop.seconds}`
    )
    // The operations after it never started a command.
    assert.deepEqual(
      others.map((item) => item.budgetStop),
      [null, null, null]
    )

    const summary = renderSummary(results, {
      failures: analyzeFailures(results)
    })
    assert.match(
      summary,
      /Stopped by the time budget while running: `composite\/discover` \(setup command, after [0-9]+ s\)\. Such a command is not counted as failed or timed out; the command timeout is 120 s\./
    )
    assert.match(summary, /- \*\*No operation was measured\.\*\*/)
  })
})

// What a GitHub runner would act on: `::name::` at the start of a line, or
// `##[name]` anywhere in one.
const workflowCommand = /^\s*::|##\[/m

test('harness logs command output as one line without workflow commands', () => {
  withTemporaryDirectory((directory) => {
    // Fails every command but --version with output a runner would act on.
    const windows = process.platform === 'win32'
    const fake = join(directory, windows ? 'luna.cmd' : 'luna')
    const hostile = [
      '::add-mask::benchmark',
      '::stop-commands::token',
      '  ::error file=a.cs,line=1::injected',
      'note ##[error]injected',
      'error: the source is ##[warning]broken',
      '::set-output name=a::b'
    ]
    writeFileSync(
      fake,
      windows
        ? [
            '@echo off',
            'if "%~1"=="--version" (echo luna 0.0.0-hostile& exit /b 0)',
            ...hostile.map((line) => `echo ${line}`),
            'exit /b 3',
            ''
          ].join('\r\n')
        : [
            '#!/bin/sh',
            'if [ "$1" = "--version" ]; then echo "luna 0.0.0-hostile"; exit 0; fi',
            ...hostile.map((line) => `printf '%s\\n' '${line}'`),
            'exit 3',
            ''
          ].join('\n')
    )
    if (!windows) chmodSync(fake, 0o755)
    const resultPath = join(directory, 'result.json')

    const result = runHarness(
      '-LunaPath',
      fake,
      '-Workspace',
      join(directory, 'w'),
      '-Tiers',
      '10',
      '-Scenarios',
      'composite',
      '-Samples',
      '1',
      '-ResultPath',
      resultPath
    )

    assert.equal(result.status, 0, result.stderr + result.stdout)
    // PowerShell colours warnings on some hosts; a runner strips that too.
    const colour = /\u001b\[[0-9;]*m/g
    const log = (result.stdout + result.stderr).replace(colour, '')
    assert.doesNotMatch(log, workflowCommand)
    // One line per failed operation, with the line that names the error.
    const warnings = log
      .split(/\r?\n/)
      .filter((line) => line.includes('[composite/install] setup failed'))
    assert.equal(warnings.length, 1, log)
    assert.match(
      warnings[0],
      /Setup command 'luna init' exited with code 3: ::add-mask::benchmark \[\.\.\.\] error: the source is ## \[warning\]broken ::set-output name=a::b$/
    )
    // The result file keeps the text as the command wrote it.
    const results = JSON.parse(readFileSync(resultPath, 'utf8'))
    assert.equal(results.failures.length, 4)
    for (const failure of results.failures) {
      assert.equal(failure.exitCode, 3)
      assert.match(failure.message, /^::stop-commands::token\r?$/m)
      assert.match(failure.message, /note ##\[error\]injected/)
    }
    // The summary shows it as text in a code span.
    assert.doesNotMatch(
      renderSummary(results, { failures: analyzeFailures(results) }),
      /^\s*::/m
    )

    // A harness that fails as a whole ends with one line as well.
    const broken = join(directory, windows ? 'broken.cmd' : 'broken')
    writeFileSync(
      broken,
      windows
        ? [
            '@echo off',
            ...hostile.map((line) => `echo ${line}`),
            'exit /b 3',
            ''
          ].join('\r\n')
        : [
            '#!/bin/sh',
            ...hostile.map((line) => `printf '%s\\n' '${line}'`),
            'exit 3',
            ''
          ].join('\n')
    )
    if (!windows) chmodSync(broken, 0o755)
    const failed = runHarness(
      '-LunaPath',
      broken,
      '-Workspace',
      join(directory, 'w2'),
      '-Scenarios',
      'startup',
      '-ResultPath',
      join(directory, 'failed.json')
    )
    assert.equal(failed.status, 1)
    assert.doesNotMatch(
      (failed.stdout + failed.stderr).replace(colour, ''),
      workflowCommand
    )
    // PowerShell wraps the message of an error at the width of the console
    // and starts every further line with a bar, so none can start with `::`.
    assert.match(
      failed.stderr.replace(colour, '').replace(/\s*\n\s*\|\s*/g, ' '),
      /The benchmark harness failed: Setup command 'luna --version' exited with code 3: /
    )
    assert.match(
      JSON.parse(readFileSync(join(directory, 'failed.json'), 'utf8'))
        .failures[0].message,
      /^::stop-commands::token\r?$/m
    )
  })
})

test('comparator errors that quote a result file carry no workflow commands', () => {
  assert.equal(
    logLine('::error::x ##[group]y\u0007'),
    ': :error::x ## [group]y'
  )
  assert.equal(logLine('  ::warning::x'), ': :warning::x')
  assert.equal(logLine('$.kind: must be x'), '$.kind: must be x')

  withTemporaryDirectory((directory) => {
    const resultsPath = join(directory, 'results.json')
    writeFileSync(resultsPath, '::error::not json\n##[error]neither')

    const result = runComparator('--results', resultsPath)

    assert.equal(result.status, 1)
    assert.match(result.stderr, /Unable to read benchmark results/)
    assert.doesNotMatch(result.stdout + result.stderr, workflowCommand)
  })
})

test('harness reports why the CLI could not be started', () => {
  withTemporaryDirectory((directory) => {
    const windows = process.platform === 'win32'
    const broken = join(directory, windows ? 'luna.exe' : 'luna')
    writeFileSync(broken, 'not an executable')
    if (!windows) chmodSync(broken, 0o755)
    const resultPath = join(directory, 'result.json')

    const result = runHarness(
      '-LunaPath',
      broken,
      '-Workspace',
      join(directory, 'w'),
      '-Scenarios',
      'startup',
      '-ResultPath',
      resultPath
    )

    assert.equal(result.status, 1, result.stderr + result.stdout)
    // Not the error of asking a process that never started whether it exited.
    assert.doesNotMatch(result.stderr, /No process is associated/)
    const results = JSON.parse(readFileSync(resultPath, 'utf8'))
    assert.deepEqual(validateResults(results), [])
    assert.equal(results.finished, true)
    assert.equal(results.failures.length, 1)
    assert.equal(results.failures[0].state, 'harness')
    assert.doesNotMatch(results.failures[0].message, /No process is associated/)
    assert.match(
      renderSummary(results, { failures: analyzeFailures(results) }),
      /- \*\*The harness failed:\*\*/
    )
  })
})

test('benchmark tooling changes trigger pull request verification', () => {
  const workflow = readFileSync('.github/workflows/cli-pr.yml', 'utf8')
  const paths = workflow.slice(
    workflow.indexOf('    paths:'),
    workflow.indexOf('permissions:')
  )

  assert.match(paths, /\n {6}- 'scripts\/Measure-CliPerformance\.ps1'\n/)
  assert.match(paths, /\n {6}- 'projects\/cli\/\*\*'\n/)
  assert.match(paths, /\n {6}- '\.github\/actions\/cli\/\*\*'\n/)
})

test('harness never asserts a measured value', () => {
  const script = readFileSync(harness, 'utf8')
  const measurement = script.slice(script.indexOf('#region Measurement'))

  assert.doesNotMatch(measurement, /\bexit\s+[1-9]/)
  assert.match(
    script,
    /a measured\ncommand that fails is recorded in the result without changing the exit code/
  )
})
