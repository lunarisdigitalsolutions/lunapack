import { execFileSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { appendFileSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { isEntryPoint } from './is-entry-point.mjs'
import {
  expectedReleaseAssetNames,
  inventories,
  verifyReleaseAssets
} from './verify-release-assets.mjs'

function gh(...args) {
  return execFileSync('gh', args, {
    encoding: 'utf8',
    maxBuffer: 16 * 1024 * 1024
  })
}

// The release-by-tag endpoint omits drafts. An API error must never be
// interpreted as permission to create another release.
export function lookup(tag, run = gh) {
  const matches = run(
    'api',
    '--paginate',
    'repos/{owner}/{repo}/releases?per_page=100',
    '--jq',
    '.[] | [.tag_name,.id] | @tsv'
  )
    .split(/\r?\n/)
    .map((line) => line.split('\t'))
    .filter(([name]) => name === tag)
  if (matches.length > 1) throw new Error(`Ambiguous releases for ${tag}`)
  if (!matches.length) return null
  const id = matches[0][1]
  if (!/^\d+$/.test(id)) throw new Error('Invalid release ID')
  return JSON.parse(run('api', `repos/{owner}/{repo}/releases/${id}`))
}

function digest(path) {
  return `sha256:${createHash('sha256').update(readFileSync(path)).digest('hex')}`
}

export function reconcile(release, files, { tag, revision, notes }, complete) {
  const title = release.draft
    ? `Luna ${tag} (staging ${revision})`
    : `Luna ${tag}`
  if (
    release.tag_name !== tag ||
    release.prerelease !== tag.includes('-') ||
    release.name !== title ||
    (release.body ?? '') !== notes ||
    (release.draft && release.author.login !== 'github-actions[bot]')
  ) {
    throw new Error(
      'Unrecognized GitHub release or draft; refusing to modify it'
    )
  }
  const missing = new Map(files)
  for (const asset of release.assets) {
    const path = missing.get(asset.name)
    if (!path || asset.state !== 'uploaded' || asset.digest !== digest(path)) {
      throw new Error(
        `Unexpected, incomplete or mismatched asset: ${asset.name}`
      )
    }
    missing.delete(asset.name)
  }
  if (missing.size && (complete || !release.draft))
    throw new Error(`Missing release assets: ${[...missing.keys()]}`)
  return [...missing.values()]
}

export function publish(files, context, run = gh) {
  const { tag, revision } = context
  for (const name of [
    ...expectedReleaseAssetNames(tag.slice(1)),
    ...inventories
  ]) {
    if (!files.has(name)) throw new Error(`Missing staged asset: ${name}`)
    digest(files.get(name))
  }
  let release = lookup(tag, run)
  if (!release) {
    run(
      'release',
      'create',
      tag,
      '--verify-tag',
      '--draft',
      ...(tag.includes('-') ? ['--prerelease'] : []),
      '--target',
      revision,
      '--title',
      `Luna ${tag} (staging ${revision})`,
      '--notes-file',
      files.get('CHANGELOG.md')
    )
    release = lookup(tag, run)
  }
  if (!release)
    throw new Error('New draft is not visible yet; retry publication')
  const missing = reconcile(release, files, context, false)
  if (!release.draft) return
  if (missing.length) run('release', 'upload', tag, ...missing)
  const staged = lookup(tag, run)
  if (staged?.id !== release.id) throw new Error('Release identity changed')
  reconcile(staged, files, context, true)
  if (staged.draft) {
    run(
      'api',
      '--method',
      'PATCH',
      `repos/{owner}/{repo}/releases/${staged.id}`,
      '-F',
      'draft=false',
      '-F',
      `prerelease=${tag.includes('-')}`,
      '-f',
      `name=Luna ${tag}`
    )
  }
}

function validateInventory(path, revision) {
  const bom = JSON.parse(readFileSync(path))
  if (
    bom.specVersion !== '1.6' ||
    !bom.components.length ||
    !bom.metadata.properties.some(
      (p) => p.name === 'lunapack:revision' && p.value === revision
    )
  ) {
    throw new Error(`Wrong revision or missing inventory: ${path}`)
  }
  execFileSync('cyclonedx', [
    'validate',
    '--input-file',
    path,
    '--fail-on-errors'
  ])
}

if (isEntryPoint(import.meta.url)) {
  const tag = process.env.GITHUB_REF_NAME
  const revision = process.env.GITHUB_SHA
  const staging = 'release-staging'
  const notes = readFileSync(join(staging, 'CHANGELOG.md'), 'utf8')
  const files = new Map(
    expectedReleaseAssetNames(tag.slice(1)).map((name) => [
      name,
      join(staging, name.startsWith('luna-cli-') ? 'distributions' : '', name)
    ])
  )
  const context = { tag, revision, notes }
  if (process.argv[2] === 'preflight') {
    const existing = lookup(tag)
    if (existing && !existing.draft) {
      const directory = join(staging, 'existing-release')
      const metadata = join(staging, 'existing-release.json')
      gh('release', 'download', tag, '--dir', directory)
      writeFileSync(metadata, JSON.stringify(existing))
      verifyReleaseAssets(staging, directory, metadata, tag.slice(1))
      for (const name of inventories) {
        const path = join(directory, name)
        validateInventory(path, revision)
        files.set(name, path)
      }
      reconcile(existing, files, context, true)
      appendFileSync(process.env.GITHUB_ENV, 'LUNA_ALREADY_PUBLISHED=true\n')
      console.log(`Verified existing GitHub Release: ${tag}`)
    } else if (existing) {
      // Only the final job has the staged inventories to compare byte for byte.
      reconcile(
        {
          ...existing,
          assets: existing.assets.filter((a) => !inventories.includes(a.name))
        },
        files,
        context,
        false
      )
    }
  } else if (process.argv[2] === 'publish') {
    for (const name of inventories) {
      const path = join(
        'sbom',
        name === 'production.cdx.json' ? '' : 'production',
        name
      )
      validateInventory(path, revision)
      files.set(name, path)
    }
    publish(files, context)
  } else throw new Error('Expected preflight or publish')
}
