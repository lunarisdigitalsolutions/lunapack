// Waits for every other check of a commit and reports one result.
//
// The workflow "Required check" runs this script for the head commit of a
// pull request or of a merge group. The job passes when every other check
// run, workflow run, and commit status of that commit succeeded or was
// skipped, and fails when one of them failed, was cancelled, or timed out.
// It needs Node.js 20 or later and no packages.
//
// Environment:
//   GITHUB_TOKEN              Token with "actions: read", "checks: read", and
//                             "statuses: read".
//   GITHUB_REPOSITORY         "owner/name". GitHub Actions sets it.
//   GITHUB_API_URL            GitHub Actions sets it.
//   GITHUB_RUN_ID             The workflow run of this job. GitHub Actions
//                             sets it. The gate leaves out the checks of its
//                             own workflow.
//   HEAD_SHA                  The commit to look at.
//   GATE_CHECK_RUN_ID         The check run of this job. Optional.
//   GATE_CHECK_NAME           The name of this job, for the messages. Optional.
//   GATE_SETTLE_SECONDS       How long the result must stay the same. 60.
//   GATE_POLL_SECONDS         The time between two looks in the first five
//                             minutes. 20.
//   GATE_SLOW_POLL_SECONDS    The time between two looks after that. 60.
//   GATE_TIMEOUT_MINUTES      When to give up on checks that still run. 60.

import { pathToFileURL } from 'node:url'

// A check with one of these conclusions does not block. "skipped" is a job
// that an "if:" condition left out. A workflow that a path filter left out
// creates no workflow run and no check run at all.
const passingConclusions = new Set(['success', 'neutral', 'skipped'])

// After this time the gate looks less often, to use fewer API requests.
const fastPollMs = 5 * 60_000

const text = (value) => (value === undefined || value === null ? '' : `${value}`)

// True when "entry" is newer than "known". The id decides between two
// entries of the same time, because GitHub counts ids upwards.
function isNewer(entry, known, time) {
  const left = Date.parse(time(entry) ?? 0) || 0
  const right = Date.parse(time(known) ?? 0) || 0
  return left === right
    ? Number(entry.id ?? 0) >= Number(known.id ?? 0)
    : left > right
}

// Sorts the checks of one commit into passed, failed, and pending.
//
// - A job that ran again has a newer check run in the same check suite. The
//   newest check run of a name counts, for each check suite on its own. Two
//   workflows with a job of the same name have two check suites, so one
//   never hides the other.
// - A workflow that started again for the same commit and the same event has
//   a newer workflow run. Only the newest run counts, so a run that the new
//   one cancelled does not block.
// - A workflow run that is queued or in progress is pending, also before its
//   jobs have check runs. A workflow run that ended without success and
//   without a failed job fails, for example a workflow file with an error.
// - "self" names the gate: "runId" is its workflow run, and "checkRunId" is
//   its check run. The gate leaves out every run of its own workflow, and
//   nothing else. A check with the same name from another workflow or
//   another app counts like every other check.
export function evaluate({
  checkRuns = [],
  statuses = [],
  workflowRuns = [],
  self = {}
}) {
  const passed = []
  const failed = []
  const pending = []

  const ownRun =
    self.runId === undefined
      ? undefined
      : workflowRuns.find((run) => text(run.id) === text(self.runId))
  if (self.runId !== undefined && !ownRun) {
    // Without its own run, the gate cannot tell which checks are its own.
    pending.push('the workflow run of this job (GitHub does not list it yet)')
  }
  const isOwn = (run) =>
    ownRun !== undefined &&
    (run.id === ownRun.id || run.workflow_id === ownRun.workflow_id)

  // The newest run of each workflow and event.
  const current = new Map()
  const runOfSuite = new Map()
  for (const run of workflowRuns) {
    runOfSuite.set(text(run.check_suite_id), run)
    if (isOwn(run)) {
      continue
    }
    const key = `${run.workflow_id}/${run.event}`
    const known = current.get(key)
    if (!known || isNewer(run, known, (entry) => entry.created_at)) {
      current.set(key, run)
    }
  }
  const isCurrent = (run) =>
    current.get(`${run.workflow_id}/${run.event}`) === run

  // The newest check run of each name, for each check suite on its own.
  const latest = new Map()
  for (const check of checkRuns) {
    if (
      self.checkRunId !== undefined &&
      text(check.id) === text(self.checkRunId)
    ) {
      continue
    }
    const suite = text(check.check_suite?.id)
    const run = suite === '' ? undefined : runOfSuite.get(suite)
    if (run && (isOwn(run) || !isCurrent(run))) {
      continue
    }
    const key = `${text(check.app?.id)}/${suite}/${check.name}`
    const known = latest.get(key)
    if (
      !known ||
      isNewer(check, known.check, (entry) => entry.started_at)
    ) {
      latest.set(key, { check, run })
    }
  }

  // The workflow runs that already have a pending or a failed check run.
  const reported = new Set()
  for (const { check, run } of latest.values()) {
    const name = run?.name ? `${run.name} / ${check.name}` : check.name
    if (check.status !== 'completed') {
      pending.push(`${name} (${check.status})`)
    } else if (passingConclusions.has(check.conclusion)) {
      passed.push(`${name} (${check.conclusion})`)
      continue
    } else {
      failed.push(`${name} (${check.conclusion})`)
    }
    if (run) {
      reported.add(run.id)
    }
  }
  for (const run of current.values()) {
    if (reported.has(run.id)) {
      continue
    }
    const name = `workflow ${run.name ?? run.path ?? run.workflow_id}`
    if (run.status !== 'completed') {
      pending.push(`${name} (${run.status})`)
    } else if (!passingConclusions.has(run.conclusion)) {
      failed.push(`${name} (${run.conclusion})`)
    }
  }

  const newestStatus = new Map()
  for (const status of statuses) {
    const known = newestStatus.get(status.context)
    if (!known || isNewer(status, known, (entry) => entry.updated_at)) {
      newestStatus.set(status.context, status)
    }
  }
  for (const status of newestStatus.values()) {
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
// - While a check or a workflow run still runs, the gate waits. After
//   "timeoutMs" it ends with "timeout".
// - When nothing is pending, the gate waits until the same picture has held
//   for "settleMs". A workflow that starts late then still counts.
// - A commit without any other check passes after "settleMs" as well.
// - The gate looks every "pollMs" in the first five minutes, and every
//   "slowPollMs" after that.
export async function runGate({
  snapshot,
  sleep,
  now,
  log = () => {},
  settleMs = 60_000,
  pollMs = 20_000,
  slowPollMs = 60_000,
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
            : list(
                'Every other check succeeded or was skipped:',
                result.passed
              ).join('\n')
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
      log(
        `Waiting for ${result.pending.length} check(s): ${result.pending.sort().join(', ')}`
      )
    }
    await sleep(
      now() - startedAt < fastPollMs ? pollMs : Math.max(pollMs, slowPollMs)
    )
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

// One look needs three requests, and more when a list has over 100 entries.
export function createSnapshot({ request, repository, sha, self }) {
  return async () => ({
    self,
    workflowRuns: await readAll(
      request,
      `/repos/${repository}/actions/runs?head_sha=${sha}`,
      (body) => body.workflow_runs ?? []
    ),
    // "all" also returns the earlier check runs of a job that ran again.
    // The script picks the newest itself, for each check suite on its own.
    checkRuns: await readAll(
      request,
      `/repos/${repository}/commits/${sha}/check-runs?filter=all`,
      (body) => body.check_runs ?? []
    ),
    statuses: await readAll(
      request,
      `/repos/${repository}/commits/${sha}/status`,
      (body) => body.statuses ?? []
    )
  })
}

// How long GitHub asks to wait before the next request, in milliseconds, or
// null when the answer is not about a rate limit.
export function rateLimitWait({ status, headers, message = '', now }) {
  if (status !== 403 && status !== 429) {
    return null
  }
  const retryAfter = Number(headers.get('retry-after'))
  if (headers.get('retry-after') !== null && Number.isFinite(retryAfter)) {
    return Math.max(1, retryAfter) * 1000
  }
  if (headers.get('x-ratelimit-remaining') === '0') {
    const reset = Number(headers.get('x-ratelimit-reset')) * 1000
    // One more second, because the clocks of GitHub and the runner differ.
    return Number.isFinite(reset) && reset > 0
      ? Math.max(1000, reset - now() + 1000)
      : 60_000
  }
  // A secondary rate limit can come without either header.
  return status === 429 || /rate limit/i.test(message) ? 60_000 : null
}

// Sends one GET request to the GitHub API.
//
// - A rate limit is not an error. The request waits as long as GitHub asks,
//   and then continues. It gives up only when the wait would end after
//   "giveUpAt".
// - An error of the server or of the network is tried three times.
// - Every other answer, for example a missing permission, ends the gate.
export function createRequest({
  apiUrl,
  token,
  fetch: send = fetch,
  sleep = (milliseconds) =>
    new Promise((resolve) => setTimeout(resolve, milliseconds)),
  now = () => Date.now(),
  log = () => {},
  giveUpAt = Infinity
}) {
  return async (path) => {
    let lastError = null
    for (let attempt = 1; attempt <= 3; ) {
      let response
      try {
        response = await send(`${apiUrl}${path}`, {
          headers: {
            accept: 'application/vnd.github+json',
            authorization: `Bearer ${token}`,
            'x-github-api-version': '2022-11-28'
          }
        })
      } catch (error) {
        lastError = error
        attempt += 1
        await sleep(attempt * 2000)
        continue
      }
      if (response.ok) {
        return await response.json()
      }
      let message = ''
      try {
        message = text((await response.json())?.message)
      } catch {
        // An answer without JSON has no message.
      }
      const wait = rateLimitWait({
        status: response.status,
        headers: response.headers,
        message,
        now
      })
      if (wait !== null) {
        if (now() + wait > giveUpAt) {
          throw new Error(
            `GitHub limits the requests of this repository for ${Math.ceil(wait / 1000)} more second(s), which is longer than the gate waits.`
          )
        }
        log(
          `GitHub limits the requests of this repository. Waiting ${Math.ceil(wait / 1000)} second(s).`
        )
        await sleep(wait)
        continue
      }
      lastError = new Error(
        `GitHub answered ${response.status} for ${path}.${message ? ` ${message}` : ''}`
      )
      if (response.status < 500) {
        break
      }
      attempt += 1
      await sleep(attempt * 2000)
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
  const required = [
    'GITHUB_TOKEN',
    'GITHUB_REPOSITORY',
    'GITHUB_RUN_ID',
    'HEAD_SHA'
  ]
  const missing = required.filter((name) => !process.env[name])
  if (missing.length > 0) {
    throw new Error(
      `These environment variables are missing: ${missing.join(', ')}.`
    )
  }
  if (!/^[0-9a-f]{40}$/.test(process.env.HEAD_SHA)) {
    throw new Error('HEAD_SHA must be a full commit SHA.')
  }
  const timeoutMs = positiveNumber('GATE_TIMEOUT_MINUTES', 60) * 60_000
  const log = (message) => console.log(message)
  const request = createRequest({
    apiUrl: process.env.GITHUB_API_URL || 'https://api.github.com',
    token: process.env.GITHUB_TOKEN,
    log,
    giveUpAt: Date.now() + timeoutMs
  })
  const result = await runGate({
    snapshot: createSnapshot({
      request,
      repository: process.env.GITHUB_REPOSITORY,
      sha: process.env.HEAD_SHA,
      self: {
        runId: process.env.GITHUB_RUN_ID,
        checkRunId: process.env.GATE_CHECK_RUN_ID || undefined
      }
    }),
    sleep: (milliseconds) =>
      new Promise((resolve) => setTimeout(resolve, milliseconds)),
    now: () => Date.now(),
    log,
    settleMs: positiveNumber('GATE_SETTLE_SECONDS', 60) * 1000,
    pollMs: Math.max(1, positiveNumber('GATE_POLL_SECONDS', 20)) * 1000,
    slowPollMs:
      Math.max(1, positiveNumber('GATE_SLOW_POLL_SECONDS', 60)) * 1000,
    timeoutMs
  })
  if (result.outcome !== 'success') {
    const job = process.env.GATE_CHECK_NAME || 'this job'
    console.log(
      `Run the job '${job}' again after the checks above passed. It does not start on its own when another job is run again.`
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
