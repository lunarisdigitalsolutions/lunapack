#!/usr/bin/env node
// Generates CATALOG.md from the pack manifests.
//
//   node scripts/packs/generate-catalog.mjs           writes CATALOG.md
//   node scripts/packs/generate-catalog.mjs --check   fails when it is out of date
//
// The settings come from scripts/packs/catalog.config.json. The output depends
// only on the manifests and the settings, so two runs give the same file.

import { readFileSync, writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

import {
  compareText,
  compareVersions,
  families,
  familyOf,
  isComposite,
  latestReleases,
  readCatalog,
  reservedPrefixOf,
  reservedPrefixes
} from './lib/catalog.mjs'

const scriptFolder = dirname(fileURLToPath(import.meta.url))
const defaultConfigPath = join(scriptFolder, 'catalog.config.json')
const command = 'node scripts/packs/generate-catalog.mjs'

const reservedPrefixTitles = {
  starter: 'Starter composites',
  foundation: 'Foundation composites',
  adopt: 'Adopt composites'
}

export function loadConfig(configPath = defaultConfigPath) {
  const config = JSON.parse(readFileSync(configPath, 'utf8'))
  const root = resolve(dirname(configPath), config.root ?? '../..')
  return {
    title: config.title,
    introduction: config.introduction ?? [],
    externalCatalog: config.externalCatalog ?? null,
    catalogFolder: resolve(root, config.catalog),
    outputPath: resolve(root, config.output)
  }
}

function cell(text) {
  return String(text).replaceAll('|', '\\|').replace(/\s+/g, ' ').trim()
}

function table(headers, rows) {
  const all = [headers, ...rows].map((row) => row.map(cell))
  const widths = headers.map((_, column) =>
    Math.max(3, ...all.map((row) => row[column].length))
  )
  const line = (row) =>
    `| ${row.map((value, column) => value.padEnd(widths[column])).join(' | ')} |`
  return [
    line(all[0]),
    `| ${widths.map((width) => '-'.repeat(width)).join(' | ')} |`,
    ...all.slice(1).map(line)
  ]
}

function packTable(packs, describeDependency) {
  return table(
    [
      'Pack',
      'Latest version',
      'Description',
      'Role',
      'Directly installable',
      'Dependencies'
    ],
    packs.map((pack) => [
      `\`${pack.id}\``,
      pack.draft ? `${pack.version} (draft)` : pack.version,
      pack.description || '-',
      isComposite(pack) ? 'Composite' : 'Part',
      pack.directInstallable ? 'Yes' : 'No',
      pack.dependencies.length === 0
        ? '-'
        : pack.dependencies.map(describeDependency).join(', ')
    ])
  )
}

export function renderCatalog(releases, config) {
  const packs = latestReleases(releases)
  const localIds = new Set(packs.map((pack) => pack.id))
  const external = config.externalCatalog
  let externalDependencyCount = 0

  const describeDependency = (dependency) => {
    const reference = dependency.version
      ? `${dependency.id}@${dependency.version}`
      : dependency.id
    if (localIds.has(dependency.id)) {
      return `\`${reference}\``
    }
    if (!external) {
      throw new Error(
        `Dependency "${reference}" is not in the catalog, and no external catalog is configured.`
      )
    }
    externalDependencyCount++
    return `\`${reference}\` (${external.name})`
  }

  const composites = packs.filter(isComposite)
  const parts = packs.filter((pack) => !isComposite(pack))
  const hidden = packs.filter((pack) => !pack.directInstallable)

  const body = []
  const section = (level, title, sectionPacks, emptyText) => {
    body.push(`${'#'.repeat(level)} ${title}`, '')
    if (sectionPacks.length === 0) {
      body.push(emptyText, '')
      return
    }
    body.push(...packTable(sectionPacks, describeDependency), '')
  }

  body.push('## Composites', '')
  body.push(
    'A composite depends on other packs and installs them together.',
    ''
  )
  for (const prefix of reservedPrefixes) {
    section(
      3,
      reservedPrefixTitles[prefix],
      composites.filter((pack) => reservedPrefixOf(pack.id) === prefix),
      `No pack uses the \`${prefix}-\` prefix yet.`
    )
  }
  section(
    3,
    'Other composites',
    composites.filter((pack) => reservedPrefixOf(pack.id) === null),
    'No other composites.'
  )

  body.push('## Parts', '')
  body.push('A part has no dependencies. Parts are grouped by family.', '')
  const partsWithoutFamily = parts.filter((pack) => familyOf(pack.id) === null)
  if (partsWithoutFamily.length > 0) {
    throw new Error(
      `These pack IDs do not start with a known family: ${partsWithoutFamily
        .map((pack) => pack.id)
        .join(', ')}.`
    )
  }
  for (const family of families) {
    const familyParts = parts.filter((pack) => familyOf(pack.id) === family)
    if (familyParts.length > 0) {
      section(3, `Family \`${family}\``, familyParts, '')
    }
  }

  body.push('## Renamed packs', '')
  const renames = releases
    .flatMap((release) =>
      release.replaces.map((oldId) => ({
        oldId,
        newId: release.id,
        version: release.version
      }))
    )
    .sort(
      (left, right) =>
        compareText(left.oldId, right.oldId) ||
        compareVersions(left.version, right.version) ||
        compareText(left.newId, right.newId)
    )
  if (renames.length === 0) {
    body.push('No pack declares an earlier ID in `replaces`.', '')
  } else {
    body.push(
      'An old ID redirects to the new ID at the same version. The list comes from the `replaces` fields.',
      '',
      ...table(
        ['Old ID', 'Redirects to', 'Version'],
        renames.map((rename) => [
          `\`${rename.oldId}\``,
          `\`${rename.newId}\``,
          rename.version
        ])
      ),
      ''
    )
  }

  const header = [
    `# ${config.title}`,
    '',
    `<!-- Generated by "${command}". Do not edit this file by hand. -->`,
    '',
    ...config.introduction.flatMap((paragraph) => [paragraph, '']),
    `This file is generated from the pack manifests. Run \`${command}\` after you change a manifest.`,
    '',
    `- Packs: ${packs.length} (${releases.length} releases)`,
    `- Composites: ${composites.length}`,
    `- Parts: ${parts.length}`,
    `- Not directly installable: ${hidden.length}`,
    '',
    'A pack that is not directly installable does not appear in `luna discover` or `luna search`. It is installed only as a dependency of another pack. A draft appears only with `--allow-draft`.',
    ''
  ]
  if (external) {
    header.push(
      externalDependencyCount === 0
        ? `No pack in this catalog depends on the [${external.label}](${external.url}) yet. Such a dependency would be marked with "(${external.name})".`
        : `A dependency marked with "(${external.name})" comes from the [${external.label}](${external.url}).`,
      ''
    )
  }

  return `${[...header, ...body].join('\n').trimEnd()}\n`
}

function main() {
  const check = process.argv.includes('--check')
  const config = loadConfig()
  const expected = renderCatalog(readCatalog(config.catalogFolder), config)

  if (!check) {
    writeFileSync(config.outputPath, expected, 'utf8')
    console.log(`Wrote ${config.outputPath}.`)
    return
  }

  let actual = null
  try {
    actual = readFileSync(config.outputPath, 'utf8').replaceAll('\r\n', '\n')
  } catch {
    // A missing file is reported as out of date.
  }
  if (actual !== expected) {
    console.error(
      `${config.outputPath} is out of date. Run "${command}" and commit the result.`
    )
    process.exitCode = 1
    return
  }
  console.log(`${config.outputPath} is up to date.`)
}

if (
  process.argv[1] &&
  import.meta.url === pathToFileURL(resolve(process.argv[1])).href
) {
  main()
}
