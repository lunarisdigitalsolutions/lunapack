import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import test from 'node:test'
import { lookup, publish } from '../github-release.mjs'
import {
  expectedReleaseAssetNames,
  inventories
} from '../verify-release-assets.mjs'

function fixture(t, tag = 'v1.2.3') {
  const dir = mkdtempSync(join(tmpdir(), 'release-'))
  t.after(() => rmSync(dir, { recursive: true, force: true }))
  const files = new Map(
    [...expectedReleaseAssetNames(tag.slice(1)), ...inventories].map((name) => {
      const path = join(dir, name)
      writeFileSync(path, name)
      return [name, path]
    })
  )
  const context = { tag, revision: 'abc', notes: 'CHANGELOG.md' }
  const state = { changes: [], release: null }
  function run(...args) {
    if (args[1] === '--paginate') return state.release ? `${tag}\t1\n` : ''
    if (args[0] === 'api' && args[1] !== '--method')
      return JSON.stringify(state.release)
    if (args[1] === 'create') {
      assert.ok(args.includes('--draft') && args.includes('--verify-tag'))
      state.changes.push('draft')
      state.release = {
        id: 1,
        tag_name: context.tag,
        author: { login: 'github-actions[bot]' },
        name: args[args.indexOf('--title') + 1],
        draft: true,
        prerelease: args.includes('--prerelease'),
        body: context.notes,
        assets: []
      }
    } else if (args[1] === 'upload') {
      assert.ok(state.release.draft && !args.includes('--clobber'))
      state.changes.push('upload')
      for (const [name, path] of files) {
        if (args.includes(path) && name !== state.omit)
          state.release.assets.push({
            name,
            state: 'uploaded',
            digest: 'sha256:' + createHash('sha256').update(name).digest('hex')
          })
      }
    } else {
      assert.ok(args.includes('PATCH') && args.includes('draft=false'))
      assert.ok(args.includes(`prerelease=${state.release.prerelease}`))
      assert.equal(state.release.assets.length, files.size)
      state.changes.push('publish')
      state.release.name = `Luna ${tag}`
      state.release.draft = false
    }
  }
  return { state, files, execute: () => publish(files, context, run) }
}

test('A draft is published only after every upload is verified; immutable retries are read-only', (t) => {
  const { state, execute } = fixture(t)
  state.omit = 'image.cdx.json'
  assert.throws(execute, /Missing release assets/)
  assert.deepEqual(state.changes, ['draft', 'upload'])
  delete state.omit
  execute()
  execute()
  state.release.assets.pop()
  assert.throws(execute, /Missing release assets/)
  assert.deepEqual(state.changes, ['draft', 'upload', 'upload', 'publish'])
})

for (const [tag, prerelease] of [
  ['v1.2.3', false],
  ['v1.2.3-rc.1', true]
]) {
  test(`Keep the prerelease flag for ${tag} through draft retries and publication`, (t) => {
    const { state, execute } = fixture(t, tag)
    state.omit = 'image.cdx.json'
    assert.throws(execute, /Missing release assets/)
    assert.equal(state.release.prerelease, prerelease)
    state.release.prerelease = !prerelease
    assert.throws(execute, /Unrecognized/)
    state.release.prerelease = prerelease
    delete state.omit
    execute()
    execute()
    state.release.prerelease = !prerelease
    assert.throws(execute, /Unrecognized/)
    assert.deepEqual(state.changes, ['draft', 'upload', 'upload', 'publish'])
  })
}

test('Reject foreign drafts, conflicting assets and incomplete staging before mutation', (t) => {
  const { state, files, execute } = fixture(t)
  state.omit = 'production.cdx.json'
  assert.throws(execute, /Missing release assets/)
  state.release.assets[0].digest = 'changed'
  assert.throws(execute, /mismatched asset/)
  state.release.author.login = 'another-author'
  assert.throws(execute, /Unrecognized/)
  files.delete('website.cdx.json')
  assert.throws(execute, /Missing staged asset/)
  assert.deepEqual(state.changes, ['draft', 'upload'])
})

test('Failed API lookups and ambiguous releases cannot create a new draft', () => {
  assert.throws(
    () =>
      lookup('v1', () => {
        throw new Error('API unavailable')
      }),
    /API unavailable/
  )
  assert.throws(() => lookup('v1', () => 'v1\t1\nv1\t2\n'), /Ambiguous/)
})
