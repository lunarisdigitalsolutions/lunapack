// Runs the script of the release notes workflow against a stand-in for the
// GitHub CLI. Set LUNA_CLI to the Luna executable for the install test.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'

import { createGhStub } from './support/github-stub.mjs'
import {
  createWorkspace,
  packFile,
  skipWithoutLuna
} from './support/workspace.mjs'

const config = '.github/release.yml'
const workflowPath = '.github/workflows/release-notes.yml'
const workflow = packFile('release-notes', `targets/${workflowPath}`)

test('a manual run creates a draft and nothing else', (t) => {
  assert.match(workflow, /^on:\n {2}workflow_dispatch:\n {4}inputs:/m)
  assert.match(workflow, /^permissions: \{\}$/m)
  const script = workflow.split(/^ +run: \|\n/m)[1].replace(/^ {10}/gm, '')
  assert.doesNotMatch(script, /\$\{\{/)

  const folder = mkdtempSync(join(tmpdir(), 'luna-release-'))
  t.after(() => rmSync(folder, { recursive: true, force: true }))
  const github = createGhStub(folder, { releases: ['v1.0.0'] })
  const file = join(folder, 'draft.ps1')
  const summary = join(folder, 'summary.md')
  writeFileSync(file, script)
  const run = (tag, previous = '') => {
    github.reset()
    const result = spawnSync('pwsh', ['-NoProfile', '-File', file], {
      encoding: 'utf8',
      env: {
        ...process.env,
        ...github.env,
        GITHUB_STEP_SUMMARY: summary,
        TAG: tag,
        PREVIOUS_TAG: previous,
        TARGET: 'a'.repeat(40)
      }
    })
    if (result.error) throw result.error
    return {
      status: result.status,
      output: result.stdout + result.stderr,
      created: github.calls().filter(([, command]) => command === 'create')
    }
  }

  const draft = run('v1.1.0', 'v1.0.0')
  assert.equal(draft.status, 0, draft.output)
  assert.deepEqual(draft.created, [
    [
      'release',
      'create',
      'v1.1.0',
      '--draft',
      '--generate-notes',
      '--title',
      'v1.1.0',
      '--target',
      'a'.repeat(40),
      '--notes-start-tag',
      'v1.0.0'
    ]
  ])
  assert.match(readFileSync(summary, 'utf8'), /https:\/\/.*v1\.1\.0/)

  for (const [tag, previous] of [
    ['v1.1.0'],
    ['--latest'],
    ['v2; Write-Host injected'],
    ['v2', '--draft=false']
  ]) {
    const refused = run(tag, previous)
    assert.notEqual(refused.status, 0, tag)
    assert.deepEqual(refused.created, [], tag)
  }
})

test('the project keeps its own categories', { skip: skipWithoutLuna }, (t) => {
  const { read, exists, install, uninstall } = createWorkspace(t)
  install('release-notes')
  const installed = [read(config), read(workflowPath)]
  assert.match(
    install('release-notes', [], { fails: true }),
    /already installed/
  )
  assert.deepEqual([read(config), read(workflowPath)], installed)
  uninstall('release-notes')
  assert.ok(!exists(config))
  assert.ok(!exists(workflowPath))

  const own = 'changelog:\n  exclude:\n    labels: [internal]\n'
  const existing = createWorkspace(t, { [config]: own })
  existing.install('release-notes')
  assert.equal(existing.read(config), own)
  existing.uninstall('release-notes')
  assert.equal(existing.read(config), own)
  assert.ok(!existing.exists(workflowPath))
})
