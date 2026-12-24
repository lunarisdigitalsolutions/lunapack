import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdtempSync, realpathSync, rmSync, symlinkSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import test from 'node:test'

const distributionDirectory = resolve(import.meta.dirname, '..')
const scripts = [
  'extract-release-notes.mjs',
  'package-distribution.mjs',
  'verify-release-assets.mjs'
]

// A junction needs no privileges on Windows; other hosts ignore the link type.
function linkDistributionDirectory(t) {
  const root = realpathSync(mkdtempSync(join(tmpdir(), 'luna-entry-test-')))
  t.after(() => rmSync(root, { recursive: true, force: true }))
  const link = join(root, 'distribution')
  symlinkSync(distributionDirectory, link, 'junction')
  return link
}

for (const script of scripts) {
  test(`Scenario_StartedThroughLinkedDirectory_ScriptRuns (${script})`, (t) => {
    const link = linkDistributionDirectory(t)

    const result = spawnSync(process.execPath, [join(link, script)], {
      encoding: 'utf8'
    })

    assert.equal(result.status, 1)
    assert.match(result.stderr, new RegExp(`Usage: node ${script}`))
  })

  test(`Scenario_StartedByRealPath_ScriptRuns (${script})`, () => {
    const result = spawnSync(
      process.execPath,
      [join(distributionDirectory, script)],
      { encoding: 'utf8' }
    )

    assert.equal(result.status, 1)
    assert.match(result.stderr, new RegExp(`Usage: node ${script}`))
  })
}
