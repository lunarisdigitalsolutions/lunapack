import {
  existsSync,
  mkdirSync,
  readFileSync,
  readdirSync,
  realpathSync,
  writeFileSync
} from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'

import { loadConfig } from '../../../../scripts/packs/generate-catalog.mjs'
import {
  dependencyLookup,
  isComposite,
  latestReleases,
  readCatalog,
  reservedPrefixOf
} from '../../../../scripts/packs/lib/catalog.mjs'
import { catalogParameters } from './catalog-parameters.mjs'

const site = fileURLToPath(new URL('../', import.meta.url))
const references = fileURLToPath(
  new URL('../../../../docs/developer/packs/reference/packs/', import.meta.url)
)
const repository = 'lunarisdigitalsolutions/lunapack'
const ref = 'main'
const packsPath = 'projects/packs'
const sourceCommand = `luna sources add github lunapack ${repository} --ref ${ref} --path ${packsPath}`
const packsUrl = `https://github.com/${repository}/tree/${ref}/${packsPath}`

export function installArguments(pack, examples) {
  return [
    'install',
    `${pack.id}@${pack.version}`,
    ...[...examples].flatMap(([name, value]) =>
      [value].flat().flatMap((item) => ['-p', `${name}=${item}`])
    )
  ]
}

function installCommand(pack, examples) {
  const [command, reference, ...options] = installArguments(pack, examples)
  return [
    'luna',
    command,
    reference,
    ...options.map((option, index) => {
      if (index % 2 === 0) return option
      const equals = option.indexOf('=')
      return `${option.slice(0, equals + 1)}${JSON.stringify(option.slice(equals + 1))}`
    })
  ].join(' ')
}

export function generatePackCatalog(releases, guidance, referenceIds) {
  const publicReleases = releases.filter((release) => !release.draft)
  const latest = latestReleases(publicReleases)
  const publicIds = new Set(latest.map(({ id }) => id))
  for (const id of Object.keys(guidance)) {
    if (!publicIds.has(id)) {
      throw new Error(
        `When-to-use guidance names an unknown public pack: ${id}`
      )
    }
  }

  const lookup = dependencyLookup(publicReleases)
  const byId = new Map()
  for (const pack of latest) {
    const type = reservedPrefixOf(pack.id) ?? 'other'
    const whenToUse = Object.hasOwn(guidance, pack.id)
      ? guidance[pack.id]
      : null
    if (type !== 'other' && !whenToUse?.trim()) {
      throw new Error(`Missing when-to-use guidance for ${pack.id}`)
    }
    const { parameters, examples } = catalogParameters(publicReleases, pack)
    byId.set(pack.id, {
      id: pack.id,
      version: pack.version,
      description: pack.description,
      tags: pack.tags,
      license: pack.license,
      author: pack.author,
      type,
      whenToUse,
      directInstallable: pack.directInstallable,
      composite: isComposite(pack),
      sourceUrl: `${packsUrl}/${pack.id}/${pack.version}`,
      sourceCommand: pack.directInstallable ? sourceCommand : null,
      installCommand: pack.directInstallable
        ? installCommand(pack, examples)
        : null,
      parameters,
      children: pack.dependencies
        .filter(lookup)
        .map(({ id, version, condition }) => ({
          id,
          version,
          condition
        })),
      usedBy: [],
      reference: referenceIds.has(pack.id)
        ? `/developer/packs/reference/packs/${pack.id}`
        : null
    })
  }
  for (const pack of byId.values()) {
    for (const id of new Set(pack.children.map((child) => child.id))) {
      byId.get(id).usedBy.push(pack.id)
    }
  }
  return [...byId.values()]
}

function main() {
  const releases = readCatalog(loadConfig().catalogFolder)
  const guidance = JSON.parse(
    readFileSync(join(site, 'packs/when-to-use.json'), 'utf8')
  )
  const referenceIds = new Set(
    readdirSync(references)
      .filter((file) => file.endsWith('.md'))
      .map((file) => file.slice(0, -3))
  )
  const output = join(site, '.generated')
  mkdirSync(output, { recursive: true })
  const packs = generatePackCatalog(releases, guidance, referenceIds)
  writeFileSync(
    join(output, 'pack-catalog.json'),
    `${JSON.stringify(packs, null, 2)}\n`
  )
  console.log(
    `Prepared the website catalog for ${packs.length} released packs.`
  )
}

if (
  process.argv[1] &&
  existsSync(process.argv[1]) &&
  realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))
) {
  main()
}
