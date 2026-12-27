// Installs every directly installable composite with the Luna CLI:
//
// - into an empty repository, and
// - into a repository that already has the shared files the composite touches.
//
// Each scenario checks that existing content survives, that a second install
// changes nothing, and that uninstall removes only what the packs added.
//
// A composite whose parameters select what it installs lists the parameter
// values to test as "variants" in composites.config.json.
//
// Set LUNA_CLI to the Luna executable. Without it the tests are skipped
// locally and fail in CI.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  cpSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { basename, dirname, extname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

import { loadConfig } from '../generate-catalog.mjs'
import {
  isComposite,
  latestReleases,
  readCatalog,
  resolveGraph
} from '../lib/catalog.mjs'

const testFolder = dirname(fileURLToPath(import.meta.url))
const fixtureFolder = join(testFolder, 'fixtures', 'existing')
const settings = JSON.parse(
  readFileSync(join(testFolder, 'composites.config.json'), 'utf8')
)
const catalogFolder = loadConfig().catalogFolder
const releases = readCatalog(catalogFolder)
const packs = latestReleases(releases)
const luna = process.env.LUNA_CLI ? resolve(process.env.LUNA_CLI) : null

// Luna keeps its own state in these paths. They are not pack output.
const stateFiles = new Set(['lunapack.yml', 'lunapack-lock.yml'])
const catalogCopy = '.catalog'

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true })
  }
})

function run(workspace, profile, ...args) {
  const result = spawnSync(luna, [...args, '--suppress-next-steps'], {
    cwd: workspace,
    encoding: 'utf8',
    env: {
      ...process.env,
      LUNAPACK_USER_PROFILE: profile,
      NO_COLOR: '1'
    },
    input: '',
    timeout: 120_000
  })
  if (result.error) {
    throw result.error
  }
  return {
    exitCode: result.status,
    output: `${result.stdout}${result.stderr}`.trim()
  }
}

function runOrFail(workspace, profile, ...args) {
  const result = run(workspace, profile, ...args)
  assert.equal(
    result.exitCode,
    0,
    `"luna ${args.join(' ')}" failed:\n${result.output}`
  )
  return result
}

function createWorkspace(existingFiles) {
  const root = mkdtempSync(join(tmpdir(), 'luna-composite-'))
  temporaryFolders.push(root)
  const workspace = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(workspace)
  mkdirSync(profile)
  // A local source must be inside the project.
  cpSync(catalogFolder, join(workspace, catalogCopy), { recursive: true })
  for (const [path, content] of existingFiles) {
    const target = join(workspace, path)
    mkdirSync(dirname(target), { recursive: true })
    writeFileSync(target, content)
  }
  runOrFail(workspace, profile, 'init')
  runOrFail(
    workspace,
    profile,
    'sources',
    'add',
    'local',
    'catalog',
    catalogCopy
  )
  return { workspace, profile }
}

function snapshot(workspace, folder = '') {
  const files = new Map()
  for (const entry of readdirSync(join(workspace, folder), {
    withFileTypes: true
  })) {
    const path = folder ? `${folder}/${entry.name}` : entry.name
    if (path === catalogCopy || stateFiles.has(path)) {
      continue
    }
    if (entry.isDirectory()) {
      for (const [child, content] of snapshot(workspace, path)) {
        files.set(child, content)
      }
    } else {
      files.set(path, readFileSync(join(workspace, path), 'utf8'))
    }
  }
  return files
}

function readState(workspace, name) {
  const path = join(workspace, name)
  return existsSync(path) ? readFileSync(path, 'utf8') : ''
}

function stateOf(workspace) {
  return [...stateFiles].map((name) => [name, readState(workspace, name)])
}

function normalize(text) {
  return text.replaceAll('\r\n', '\n').replace(/\s+$/, '')
}

function deepContains(actual, expected) {
  if (Array.isArray(expected)) {
    return (
      Array.isArray(actual) &&
      expected.every((item) =>
        actual.some((other) => deepContains(other, item))
      )
    )
  }
  if (expected && typeof expected === 'object') {
    return (
      actual &&
      typeof actual === 'object' &&
      !Array.isArray(actual) &&
      Object.entries(expected).every(([key, value]) =>
        deepContains(actual[key], value)
      )
    )
  }
  return actual === expected
}

// Existing content survives when every original line is still there in the
// same order, or, for JSON, when every original value is still there.
function assertContentSurvives(path, original, current, stage) {
  assert.notEqual(current, undefined, `${path} was removed ${stage}.`)
  if (extname(path) === '.json') {
    assert.ok(
      deepContains(JSON.parse(current), JSON.parse(original)),
      `${path} lost existing JSON values ${stage}.`
    )
    return
  }
  const currentLines = normalize(current).split('\n')
  let position = 0
  for (const line of normalize(original).split('\n')) {
    const found = currentLines.indexOf(line, position)
    assert.notEqual(
      found,
      -1,
      `${path} lost the existing line "${line}" ${stage}.`
    )
    position = found + 1
  }
}

function targetsOf(graph) {
  const targets = new Map()
  for (const release of graph) {
    for (const file of release.managedFiles) {
      if (!file.source || file.target.includes('{{')) {
        continue
      }
      const path = file.target.replaceAll('\\', '/').replace(/^\.\//, '')
      const methods = targets.get(path) ?? []
      methods.push({
        pack: release.id,
        type: file.strategy.type,
        method: file.strategy.method
      })
      targets.set(path, methods)
    }
  }
  return targets
}

function isMerge(strategy, method) {
  return strategy.type === 'merge' && (!method || strategy.method === method)
}

function fixtureFor(path) {
  for (const candidate of [
    join(fixtureFolder, path),
    join(fixtureFolder, basename(path)),
    join(fixtureFolder, `_default${extname(path)}`),
    join(fixtureFolder, '_default.txt')
  ]) {
    if (existsSync(candidate)) {
      return readFileSync(candidate, 'utf8')
    }
  }
  throw new Error(`No fixture for ${path}.`)
}

// The files a repository would already have: every target that packs merge
// into, and every well-known shared file, whatever the strategy.
function existingFilesFor(targets) {
  const files = new Map()
  for (const [path, strategies] of targets) {
    if (
      strategies.some((strategy) => isMerge(strategy)) ||
      settings.sharedFiles.includes(path)
    ) {
      files.set(path, fixtureFor(path))
    }
  }
  return files
}

// Says whether a reference condition holds for the parameter values of the
// release that declares it. It reads comparisons with "==" and "!=" that are
// joined with "&&" and "||", which is what the tier conditions use. A
// reference with another kind of condition counts as active. A parameter
// without a value and without a default is the empty string, as in Luna, so
// that `name != ""` selects a reference only when the value is given.
function referenceIsActive(dependency, release, variant) {
  if (!dependency.condition) {
    return true
  }
  const valueOf = (name) =>
    variant.parameters?.[name] ?? release.parameters?.[name]?.default ?? ''
  const alternatives = dependency.condition.split('||').map((alternative) =>
    alternative.split('&&').map((term) => {
      const match = term.trim().match(/^(\w+)\s*(==|!=)\s*"([^"]*)"$/)
      if (!match) {
        return null
      }
      const equal = String(valueOf(match[1])) === match[3]
      return match[2] === '==' ? equal : !equal
    })
  )
  if (alternatives.flat().includes(null)) {
    return true
  }
  return alternatives.some((terms) => terms.every(Boolean))
}

// The releases that take part in the install of a variant. Luna rejects a
// parameter that only a left-out release declares.
function activeGraph(composite, variant) {
  return resolveGraph(releases, composite, (dependency, release) =>
    referenceIsActive(dependency, release, variant)
  )
}

function parameterArguments(graph, variant) {
  // A variant value that no release of the install declares would be left
  // out without a word, and the variant would then test something else.
  for (const name of Object.keys(variant.parameters ?? {})) {
    assert.ok(
      graph.some((release) => name in release.parameters),
      `The variant "${variant.name}" sets the parameter "${name}", which no pack that takes part in this install declares.`
    )
  }
  const values = new Map()
  for (const release of graph) {
    for (const [name, declaration] of Object.entries(release.parameters)) {
      const configured =
        variant.parameters?.[name] ?? settings.parameters?.[release.id]?.[name]
      if (configured !== undefined) {
        values.set(name, configured)
      } else if (
        declaration?.required === true &&
        declaration.default !== undefined &&
        declaration.default !== null &&
        !values.has(name)
      ) {
        // Luna prompts for a required choice even when it has a default, so
        // the default is passed explicitly.
        values.set(name, declaration.default)
      } else if (
        declaration?.required === true &&
        (declaration.default === undefined || declaration.default === null) &&
        !values.has(name)
      ) {
        values.set(name, defaultValue(name, declaration))
      }
    }
  }
  return [...values].flatMap(([name, value]) =>
    [value].flat().flatMap((item) => ['--parameter', `${name}=${item}`])
  )
}

function defaultValue(name, declaration) {
  if (declaration.type === 'bool') {
    return 'false'
  }
  if (declaration.type === 'enum') {
    return String(declaration.values[0])
  }
  if (/url$/i.test(name)) {
    return 'https://example.com/fixture'
  }
  if (/email$/i.test(name)) {
    return 'fixture@example.com'
  }
  return 'Fixture'
}

// True when every managed file of the graph is a single file that Luna copies
// with skip-if-exists and that the workspace already has.
function keepsEveryFile(graph, targets, existing) {
  const count = graph.reduce(
    (sum, release) => sum + release.managedFiles.length,
    0
  )
  const kept = [...targets].filter(
    ([path, methods]) =>
      existing.has(path) &&
      methods.every(
        (entry) => entry.type === 'copy' && entry.method === 'skip-if-exists'
      )
  )
  const keptCount = kept.reduce((sum, [, methods]) => sum + methods.length, 0)
  return count > 0 && keptCount === count
}

function exercise(composite, existingFiles, variant = {}) {
  const graph = resolveGraph(releases, composite)
  const targets = targetsOf(graph)
  const { workspace, profile } = createWorkspace(existingFiles)
  const lifecycle = ['--scripts', 'skip', '--skip-instructions']
  const before = snapshot(workspace)

  runOrFail(
    workspace,
    profile,
    'install',
    composite.id,
    ...lifecycle,
    ...parameterArguments(activeGraph(composite, variant), variant)
  )
  const installed = snapshot(workspace)
  // A variant names the files that its parameter values select or leave out.
  // Only the empty repository proves "installs" and "omits". The existing
  // repository has every shared file before the install, so "installs" holds
  // whatever the variant selects, and "omits" is not checked for a file that
  // was there before.
  for (const path of variant.installs ?? []) {
    assert.ok(installed.has(path), `${path} is missing after install.`)
  }
  for (const path of variant.omits ?? []) {
    if (!before.has(path)) {
      assert.ok(!installed.has(path), `${path} was installed.`)
    }
  }
  // An install that does nothing would pass every later check. The exception
  // is a graph whose files all exist already and are all kept by Luna.
  if (keepsEveryFile(graph, targets, before)) {
    assert.deepEqual(
      [...installed],
      [...before],
      'The install changed a file that the packs keep when it exists.'
    )
  } else {
    assert.notDeepEqual(
      [...installed],
      [...before],
      'The install changed no file.'
    )
  }
  assert.match(
    readState(workspace, 'lunapack.yml'),
    new RegExp(`id: ${composite.id}$`, 'm'),
    'lunapack.yml does not list the composite after install.'
  )
  const installedState = stateOf(workspace)
  for (const [path, original] of existingFiles) {
    assertContentSurvives(path, original, installed.get(path), 'by install')
  }
  for (const [path, content] of installed) {
    if (extname(path) === '.json') {
      assert.doesNotThrow(
        () => JSON.parse(content),
        `${path} is not valid JSON after install.`
      )
    }
  }

  // A second install must not change any file, whatever its exit code.
  run(
    workspace,
    profile,
    'install',
    composite.id,
    ...lifecycle,
    ...parameterArguments(activeGraph(composite, variant), variant)
  )
  assert.deepEqual(
    [...snapshot(workspace)],
    [...installed],
    'A second install changed files.'
  )
  assert.deepEqual(
    stateOf(workspace),
    installedState,
    'A second install changed lunapack.yml or lunapack-lock.yml.'
  )

  runOrFail(workspace, profile, 'uninstall', composite.id, ...lifecycle)
  const removed = snapshot(workspace)
  for (const [path, original] of existingFiles) {
    assertContentSurvives(path, original, removed.get(path), 'by uninstall')
    const strategies = targets.get(path) ?? []
    if (strategies.every((strategy) => isMerge(strategy, 'section'))) {
      assert.equal(
        normalize(removed.get(path)),
        normalize(original),
        `${path} still has pack content after uninstall.`
      )
    }
  }
  for (const [path, content] of removed) {
    if (before.has(path)) {
      continue
    }
    // Luna keeps line and JSON merge targets on uninstall, and it keeps the
    // file of a removed section. Every other new file must be gone.
    const strategies = targets.get(path) ?? []
    assert.ok(
      strategies.length > 0 &&
        strategies.every((strategy) => isMerge(strategy)),
      `${path} was added by install and is still there after uninstall.`
    )
    if (strategies.every((strategy) => isMerge(strategy, 'section'))) {
      assert.equal(
        normalize(content),
        '',
        `${path} still has pack content after uninstall.`
      )
    }
  }
  assert.match(
    readFileSync(join(workspace, 'lunapack.yml'), 'utf8'),
    /^packs: \[\]$/m,
    'lunapack.yml still lists packs after uninstall.'
  )
}

const composites = packs.filter(
  (pack) => isComposite(pack) && pack.directInstallable && !pack.draft
)

describe('pack catalog', () => {
  it('has composites to test', () => {
    assert.ok(composites.length > 0)
  })

  it('can reach every hidden pack from a directly installable pack', () => {
    const reachable = new Set()
    for (const pack of packs.filter((entry) => entry.directInstallable)) {
      for (const release of resolveGraph(releases, pack)) {
        reachable.add(release.id)
      }
    }
    const unreachable = packs
      .filter((pack) => !pack.directInstallable && !reachable.has(pack.id))
      .map((pack) => pack.id)
    assert.deepEqual(unreachable, [])
  })

  it('requires the Luna CLI in CI', () => {
    assert.ok(luna || !process.env.CI, 'Set LUNA_CLI to the Luna executable.')
  })
})

for (const composite of composites) {
  const graph = resolveGraph(releases, composite)
  const needsNetwork = graph.some((release) => release.externalSources)
  const known = settings.knownFailures?.[composite.id] ?? {}
  const options = (scenario) => ({
    skip: !luna
      ? 'LUNA_CLI is not set'
      : needsNetwork
        ? 'the composite needs an external Git source'
        : false,
    todo: known[scenario]?.reason ?? false
  })
  // A known failure must still fail for the registered reason. When the pack
  // is fixed, this check fails until the entry is removed from the config.
  const stillFails = (scenario, existingFiles, variant) => {
    if (!known[scenario]) {
      return
    }
    it(
      `still fails for the known reason (${scenario})`,
      { skip: options(scenario).skip },
      () => {
        assert.throws(
          () => exercise(composite, existingFiles(), variant),
          (error) => String(error.message).includes(known[scenario].match),
          `Expected a failure that mentions "${known[scenario].match}". Remove the knownFailures entry when the pack is fixed.`
        )
      }
    )
  }

  const existingRepository = () => {
    const existingFiles = existingFilesFor(targetsOf(graph))
    // Files that the settings name for this composite: a file that the packs
    // keep when it exists, or a file next to the ones that they install.
    for (const path of settings.existingFiles?.[composite.id] ?? []) {
      existingFiles.set(path, fixtureFor(path))
    }
    // A file that no pack touches must stay unchanged too.
    existingFiles.set(
      'docs/existing-notes.md',
      readFileSync(join(fixtureFolder, 'bystander.md'), 'utf8')
    )
    return existingFiles
  }

  // A composite is installed once with its default parameter values, or once
  // for each variant that the settings list for it.
  for (const variant of settings.variants?.[composite.id] ?? [{}]) {
    const suffix = variant.name ? ` (${variant.name})` : ''
    describe(`composite ${composite.id}@${composite.version}${suffix}`, () => {
      it('installs into an empty repository', options('empty'), () => {
        exercise(composite, new Map(), variant)
      })
      stillFails('empty', () => new Map(), variant)

      it(
        'installs into a repository that already has its shared files',
        options('existing'),
        () => exercise(composite, existingRepository(), variant)
      )
      stillFails('existing', existingRepository, variant)
    })
  }
}
