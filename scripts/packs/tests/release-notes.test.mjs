// Runs the script of the release notes workflow against a stand-in for the
// GitHub CLI. Set LUNA_CLI to the Luna executable for the install test.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'

import { createGhStub, stubRepositoryName } from './support/github-stub.mjs'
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
  const head = 'a'.repeat(40)
  const other = 'b'.repeat(40)
  const commit = (sha) => ({ type: 'commit', sha })
  const tag = (sha) => ({ type: 'tag', sha })
  const github = createGhStub(folder, {
    releases: ['v1.0.0'],
    tags: {
      'v2.0.0': commit(head),
      'v2.0.1': tag('annotated'),
      'v3.0.0': commit(other),
      'v3.0.1': tag('moved')
    },
    tagObjects: {
      annotated: tag('nested'),
      nested: commit(head),
      moved: commit(other)
    }
  })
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
        GH_REPO: stubRepositoryName,
        GITHUB_STEP_SUMMARY: summary,
        TAG: tag,
        PREVIOUS_TAG: previous,
        TARGET: head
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

  // The tag above was missing. An existing one must be at the selected commit.
  for (const name of ['v2.0.0', 'v2.0.1']) {
    const matching = run(name)
    assert.equal(matching.status, 0, matching.output)
    assert.equal(matching.created.length, 1, name)
  }
  for (const name of ['v3.0.0', 'v3.0.1']) {
    const different = run(name)
    assert.notEqual(different.status, 0, name)
    assert.match(different.output, /exists and points at/)
    assert.deepEqual(different.created, [], name)
  }
  const state = join(folder, 'state.json')
  writeFileSync(
    state,
    JSON.stringify({ ...github.state(), tagLookupFails: true })
  )
  const unknown = run('v4.0.0')
  assert.notEqual(unknown.status, 0)
  assert.match(unknown.output, /Cannot look up the tag/)
  assert.deepEqual(unknown.created, [])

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
