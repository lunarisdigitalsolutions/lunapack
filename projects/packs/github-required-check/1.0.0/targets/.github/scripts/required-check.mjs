// Waits for every other check of a commit and reports one result.
//
// The workflow "Required check" runs this script for the head commit of a
// pull request. The job passes when every other check run and commit status
// of that commit succeeded or was skipped, and fails when one of them failed,
// was cancelled, or timed out. It needs Node.js 20 or later and no packages.
//
// Environment:
//   GITHUB_TOKEN              Token with "checks: read" and "statuses: read".
//   GITHUB_REPOSITORY         "owner/name". GitHub Actions sets it.
//   GITHUB_API_URL            GitHub Actions sets it.
//   HEAD_SHA                  The commit to look at.
//   GATE_CHECK_NAME           The name of the job that runs this script.
//   GATE_CHECK_RUN_ID         The check run of that job. Optional.
//   GATE_SETTLE_SECONDS       How long the result must stay the same. 60.
//   GATE_POLL_SECONDS         The time between two looks. 20.
//   GATE_TIMEOUT_MINUTES      When to give up on checks that still run. 60.

import { pathToFileURL } from 'node:url'

// A check run with one of these conclusions does not block. "skipped" is a
// job that an "if:" condition left out. A workflow that a path filter left
// out creates no check run at all.
const passingConclusions = new Set(['success', 'neutral', 'skipped'])

// Keeps the newest entry of each name. A job that ran again has a newer check
// run with the same name.
function latestByName(entries, name, time) {
  const latest = new Map()
  for (const entry of entries) {
    const current = latest.get(name(entry))
    if (!current || Date.parse(time(entry) ?? 0) >= Date.parse(time(current) ?? 0)) {
      latest.set(name(entry), entry)
    }
  }
  return [...latest.values()]
}

// Sorts the checks of one commit into passed, failed, and pending.
// "self" names the job that runs the gate, so that it does not wait for
// itself: "name" leaves out every run of that job, and "checkRunId" leaves
// out this run also when the name in the workflow was changed.
export function evaluate({ checkRuns = [], statuses = [], self = {} }) {
  const others = checkRuns.filter(
    (run) =>
      run.name !== self.name &&
      (self.checkRunId === undefined ||
        String(run.id) !== String(self.checkRunId))
  )
  const runs = latestByName(
    others,
    (run) => `${run.app?.id ?? ''}/${run.name}`,
    (run) => run.started_at
  )
  const passed = []
  const failed = []
  const pending = []
  for (const run of runs) {
    if (run.status !== 'completed') {
      pending.push(`${run.name} (${run.status})`)
    } else if (passingConclusions.has(run.conclusion)) {
      passed.push(`${run.name} (${run.conclusion})`)
    } else {
      failed.push(`${run.name} (${run.conclusion})`)
    }
  }
  for (const status of latestByName(
    statuses,
    (entry) => entry.context,
    (entry) => entry.updated_at
  )) {
    if (status.state === 'success') {
      passed.push(`${status.context} (success)`)
    } else if (status.state === 'pending') {
      pending.push(`${status.context} (pending)`)
    } else {
      failed.push(`${status.context} (${status.state})`)
    }
  }
  const state =
    failed.length > 0 ? 'failure' : pending.length > 0 ? 'pending' : 'success'
  // The fingerprint changes when a check appears or changes its result.
  const fingerprint = [...passed, ...failed, ...pending].sort().join('\n')
  return { state, passed, failed, pending, fingerprint }
}

function list(title, entries) {
  return entries.length === 0
    ? []
    : [title, ...entries.sort().map((entry) => `  - ${entry}`)]
}

// Looks at the checks until the result is final.
//
// - A failed check ends the gate at once with "failure".
// - While a check still runs, the gate waits. After "timeoutMs" it ends with
//   "timeout".
// - When nothing is pending, the gate waits until the same picture has held
//   for "settleMs". A workflow that starts late then still counts.
// - A commit without any other check passes after "settleMs" as well.
export async function runGate({
  snapshot,
  sleep,
  now,
  log = () => {},
  settleMs = 60_000,
  pollMs = 20_000,
  timeoutMs = 60 * 60_000
}) {
  const startedAt = now()
  let stableSince = null
  let stableFingerprint = null
  for (;;) {
    const result = evaluate(await snapshot())
    if (result.state === 'failure') {
      log(list('These checks did not succeed:', result.failed).join('\n'))
      return { outcome: 'failure', ...result }
    }
    if (result.state === 'success') {
      if (stableFingerprint !== result.fingerprint) {
        stableFingerprint = result.fingerprint
        stableSince = now()
      }
      if (now() - stableSince >= settleMs) {
        log(
          result.passed.length === 0
            ? 'No other check reported for this commit.'
            : list('Every other check succeeded or was skipped:', result.passed).join('\n')
        )
        return { outcome: 'success', ...result }
      }
    } else {
      stableFingerprint = null
      stableSince = null
    }
    if (now() - startedAt >= timeoutMs) {
      log(
        [
          'The gate gave up waiting.',
          ...list('These checks did not finish in time:', result.pending)
        ].join('\n')
      )
      return { outcome: 'timeout', ...result }
    }
    if (result.pending.length > 0) {
      log(`Waiting for ${result.pending.length} check(s): ${result.pending.sort().join(', ')}`)
    }
    await sleep(pollMs)
  }
}

// Reads every page of a GitHub list.
async function readAll(request, path, select) {
  const entries = []
  for (let page = 1; ; page += 1) {
    const separator = path.includes('?') ? '&' : '?'
    const body = await request(`${path}${separator}per_page=100&page=${page}`)
    const items = select(body)
    entries.push(...items)
    if (items.length < 100) {
      return entries
    }
  }
}

export function createSnapshot({ request, repository, sha, self }) {
  return async () => ({
    self,
    checkRuns: await readAll(
      request,
      `/repos/${repository}/commits/${sha}/check-runs?filter=latest`,
      (body) => body.check_runs ?? []
    ),
    statuses: await readAll(
      request,
      `/repos/${repository}/commits/${sha}/status`,
      (body) => body.statuses ?? []
    )
  })
}

function createRequest({ apiUrl, token }) {
  return async (path) => {
    let lastError = null
    // A single failed request must not fail the gate.
    for (let attempt = 1; attempt <= 3; attempt += 1) {
      try {
        const response = await fetch(`${apiUrl}${path}`, {
          headers: {
            accept: 'application/vnd.github+json',
            authorization: `Bearer ${token}`,
            'x-github-api-version': '2022-11-28'
          }
        })
        if (response.ok) {
          return await response.json()
        }
        lastError = new Error(`GitHub answered ${response.status} for ${path}.`)
        if (response.status < 500 && response.status !== 429) {
          break
        }
      } catch (error) {
        lastError = error
      }
      await new Promise((resolve) => setTimeout(resolve, attempt * 2000))
    }
    throw lastError
  }
}

function positiveNumber(name, fallback) {
  const value = process.env[name]
  if (value === undefined || value === '') {
    return fallback
  }
  const number = Number(value)
  if (!Number.isFinite(number) || number < 0) {
    throw new Error(`${name} must be a number that is not negative.`)
  }
  return number
}

async function main() {
  const required = ['GITHUB_TOKEN', 'GITHUB_REPOSITORY', 'HEAD_SHA', 'GATE_CHECK_NAME']
  const missing = required.filter((name) => !process.env[name])
  if (missing.length > 0) {
    throw new Error(`These environment variables are missing: ${missing.join(', ')}.`)
  }
  if (!/^[0-9a-f]{40}$/.test(process.env.HEAD_SHA)) {
    throw new Error('HEAD_SHA must be a full commit SHA.')
  }
  const request = createRequest({
    apiUrl: process.env.GITHUB_API_URL || 'https://api.github.com',
    token: process.env.GITHUB_TOKEN
  })
  const result = await runGate({
    snapshot: createSnapshot({
      request,
      repository: process.env.GITHUB_REPOSITORY,
      sha: process.env.HEAD_SHA,
      self: {
        name: process.env.GATE_CHECK_NAME,
        checkRunId: process.env.GATE_CHECK_RUN_ID || undefined
      }
    }),
    sleep: (milliseconds) =>
      new Promise((resolve) => setTimeout(resolve, milliseconds)),
    now: () => Date.now(),
    log: (message) => console.log(message),
    settleMs: positiveNumber('GATE_SETTLE_SECONDS', 60) * 1000,
    pollMs: Math.max(1, positiveNumber('GATE_POLL_SECONDS', 20)) * 1000,
    timeoutMs: positiveNumber('GATE_TIMEOUT_MINUTES', 60) * 60_000
  })
  if (result.outcome !== 'success') {
    console.log(
      'Run this job again after the checks above passed. It does not start on its own when another job is run again.'
    )
    process.exitCode = 1
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main().catch((error) => {
    console.log(`The gate could not read the checks: ${error.message}`)
    process.exitCode = 1
  })
}
