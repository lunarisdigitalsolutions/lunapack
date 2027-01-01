import { spawnSync } from 'node:child_process'
import { isEntryPoint } from './is-entry-point.mjs'

// Match the original projects/cli/** trigger over the entire push, including
// mixed pushes and multiple commits. A missing comparison must never publish.
export function mainRelease(before, after, git = spawnSync) {
  if (![before, after].every((sha) => /^[a-f0-9]{40}$/.test(sha))) {
    throw new Error('Expected push commit IDs')
  }
  if (before === '0'.repeat(40)) return 'inventory'
  const { status, error } = git('git', [
    'diff',
    '--quiet',
    before,
    after,
    '--',
    'projects/cli/'
  ])
  if (error || ![0, 1].includes(status))
    throw error ?? new Error('Cannot compare the main push')
  return status === 1 ? 'preview' : 'inventory'
}

if (isEntryPoint(import.meta.url)) {
  console.log(mainRelease(process.env.PUSH_BEFORE, process.env.GITHUB_SHA))
}
