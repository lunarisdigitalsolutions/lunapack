// Reads every pack manifest below a catalog folder.

import { readdirSync, readFileSync } from 'node:fs'
import { join, relative, sep } from 'node:path'

import { parseYaml } from './yaml-subset.mjs'

// The fixed family list. Longer families must match first, so that
// "azure-devops-pipeline-setup" belongs to "azure-devops", not to "azure".
export const families = [
  'repository',
  'docs',
  'sdlc',
  'dotnet',
  'web',
  'github',
  'azure-devops',
  'azure',
  'security',
  'release',
  'ops',
  'agent',
  'lint-staged',
  'husky',
  'lunapack'
]

// Prefixes that are reserved for composites people install directly.
export const reservedPrefixes = ['starter', 'foundation', 'adopt']

export function compareText(left, right) {
  return left < right ? -1 : left > right ? 1 : 0
}

export function compareVersions(left, right) {
  const parse = (version) => {
    const [core, prerelease = ''] = String(version).split('+')[0].split('-', 2)
    return { numbers: core.split('.').map(Number), prerelease }
  }
  const a = parse(left)
  const b = parse(right)
  for (let i = 0; i < 3; i++) {
    const difference = (a.numbers[i] ?? 0) - (b.numbers[i] ?? 0)
    if (difference !== 0) {
      return difference
    }
  }
  if (a.prerelease === b.prerelease) {
    return 0
  }
  if (a.prerelease === '') {
    return 1
  }
  if (b.prerelease === '') {
    return -1
  }
  return compareText(a.prerelease, b.prerelease)
}

export function familyOf(id) {
  const matches = families.filter(
    (family) => id === family || id.startsWith(`${family}-`)
  )
  matches.sort((left, right) => right.length - left.length)
  return matches[0] ?? null
}

export function reservedPrefixOf(id) {
  return reservedPrefixes.find((prefix) => id.startsWith(`${prefix}-`)) ?? null
}

function findManifests(folder) {
  const found = []
  const entries = readdirSync(folder, { withFileTypes: true }).sort((a, b) =>
    compareText(a.name, b.name)
  )
  for (const entry of entries) {
    const path = join(folder, entry.name)
    if (entry.isDirectory()) {
      found.push(...findManifests(path))
    } else if (entry.name === 'pack.yml') {
      found.push(path)
    }
  }
  return found
}

function readStrategy(file) {
  let type = 'copy'
  let method = null
  const strategy = file.strategy
  if (typeof strategy === 'string') {
    ;[type, method = null] = strategy.split(':', 2)
  } else if (strategy && typeof strategy === 'object') {
    type = strategy.type ?? type
    method = strategy.method ?? null
  }
  if (typeof file.method === 'string') {
    method = file.method
  }
  return { type, method }
}

function readManagedFiles(manifest) {
  return (manifest.managedFiles ?? []).map((file) => ({
    source: file.source ?? null,
    directory: file.directory ?? null,
    glob: file.glob ?? null,
    target: String(file.target ?? ''),
    template: file.template === true,
    conditional: file.condition !== undefined && file.condition !== null,
    strategy: readStrategy(file)
  }))
}

// Returns one entry per release, sorted by ID and then by version.
export function readCatalog(catalogFolder) {
  const releases = findManifests(catalogFolder).map((path) => {
    const location = relative(catalogFolder, path).split(sep).join('/')
    const manifest = parseYaml(readFileSync(path, 'utf8'), location)
    if (!manifest || typeof manifest !== 'object' || Array.isArray(manifest)) {
      throw new Error(`${location}: the manifest must be a mapping.`)
    }
    for (const field of ['id', 'version']) {
      if (manifest[field] === undefined || manifest[field] === null) {
        throw new Error(`${location}: "${field}" is missing.`)
      }
    }
    const id = String(manifest.id)
    const version = String(manifest.version)
    if (location !== `${id}/${version}/pack.yml`) {
      throw new Error(
        `${location}: a release must live at ${id}/${version}/pack.yml.`
      )
    }
    return {
      id,
      version,
      folder: join(catalogFolder, id, version),
      description: String(manifest.description ?? '').trim(),
      tags: (manifest.tags ?? []).map(String),
      license: manifest.license ?? null,
      author: manifest.author ?? null,
      draft: manifest.draft === true,
      directInstallable: manifest.directInstallable !== false,
      replaces: (manifest.replaces ?? []).map(String),
      dependencies: (manifest.packs ?? []).map((dependency) => ({
        id: String(dependency.id),
        version:
          dependency.version === undefined || dependency.version === null
            ? null
            : String(dependency.version),
        condition:
          dependency.condition === undefined || dependency.condition === null
            ? null
            : String(dependency.condition),
        parameters: dependency.parameters ?? {}
      })),
      parameters: manifest.parameters ?? {},
      externalSources: manifest.sources ?? null,
      managedFiles: readManagedFiles(manifest)
    }
  })
  releases.sort(
    (left, right) =>
      compareText(left.id, right.id) ||
      compareVersions(left.version, right.version)
  )
  return releases
}

// Returns the newest release of every pack ID, sorted by ID.
export function latestReleases(releases) {
  const latest = new Map()
  for (const release of releases) {
    const current = latest.get(release.id)
    if (!current || compareVersions(release.version, current.version) > 0) {
      latest.set(release.id, release)
    }
  }
  return [...latest.values()].sort((left, right) =>
    compareText(left.id, right.id)
  )
}

export function isComposite(release) {
  return release.dependencies.length > 0
}

// Returns the releases a release pulls in, itself first, dependencies in
// declaration order, each release once. "isActive" can leave out a dependency,
// for example one whose condition is false. It receives the dependency and
// the release that declares it.
export function dependencyLookup(releases) {
  const byReference = new Map(
    releases.map((release) => [`${release.id}@${release.version}`, release])
  )
  const latest = new Map(
    latestReleases(releases).map((release) => [release.id, release])
  )
  return ({ id, version }) =>
    version ? byReference.get(`${id}@${version}`) : latest.get(id)
}

export function resolveGraph(
  releases,
  root,
  isActive = () => true,
  { dependenciesFirst = false } = {}
) {
  const lookup = dependencyLookup(releases)
  const seen = new Set()
  const graph = []
  const visit = (release) => {
    const reference = `${release.id}@${release.version}`
    if (seen.has(reference)) {
      return
    }
    seen.add(reference)
    if (!dependenciesFirst) graph.push(release)
    for (const dependency of release.dependencies) {
      if (!isActive(dependency, release)) {
        continue
      }
      const target = lookup(dependency)
      if (target) {
        visit(target)
      }
    }
    if (dependenciesFirst) graph.push(release)
  }
  visit(root)
  return graph
}
