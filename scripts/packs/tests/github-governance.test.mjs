// Installs the GitHub governance packs and runs what they install:
//
// - Each pack installs into an empty repository and into one that already has
//   its files, installs a second time without a change, and uninstalls.
// - All nine install together with the three foundations. The result passes
//   the workflow check and the checks of the documentation foundation.
// - The generated Dependabot, Renovate, ruleset, and label files are valid.
// - Every catalog workflow passes actionlint. Workflows and action manifests
//   pass the pin check, and zizmor reports exactly the known findings.
// - The ruleset script and the label script change nothing without -Apply.
//   They talk to a stand-in for the GitHub CLI and never to GitHub.
// - The gate script decides as its page says for simulated sets of checks.
// - The format check fails on a file that the format task changes.
//
// Set LUNA_CLI to the Luna executable. The scripts need PowerShell 7 (pwsh).
// Without them the tests are skipped locally and fail in CI. The test
// downloads actionlint, zizmor, and two JSON schemas, each with a checksum,
// and installs Node.js packages once.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import {
  appendFileSync,
  copyFileSync,
  cpSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { createRequire } from 'node:module'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'
import { fileURLToPath, pathToFileURL } from 'node:url'

import { loadConfig } from '../generate-catalog.mjs'
import { latestReleases, readCatalog, resolveGraph } from '../lib/catalog.mjs'
import { validate } from '../lib/json-schema-subset.mjs'
import { parseYaml } from '../lib/yaml-subset.mjs'
import {
  changingCalls,
  createGhStub,
  stubRepositoryName
} from './support/github-stub.mjs'

const testFolder = dirname(fileURLToPath(import.meta.url))
const catalogFolder = loadConfig().catalogFolder
const releases = readCatalog(catalogFolder)
const catalogCopy = '.catalog'
const luna = process.env.LUNA_CLI ? resolve(process.env.LUNA_CLI) : null
const has = (command, args) =>
  spawnSync(command, args, { encoding: 'utf8' }).status === 0
const hasPwsh = has('pwsh', ['-NoLogo', '-NoProfile', '-Command', 'exit 0'])
const skip = !luna
  ? 'LUNA_CLI is not set'
  : !hasPwsh
    ? 'pwsh is not installed'
    : false
const skipScripts = !hasPwsh ? 'pwsh is not installed' : false
const minutes = 60_000
const lifecycle = ['--scripts', 'skip', '--skip-instructions']

// The nine packs of this test, with the parameters that an install needs.
const governancePacks = [
  ['repository-codeowners', ['defaultOwner=@example-org/maintainers']],
  ['repository-pull-request-template', []],
  ['github-ruleset', []],
  ['github-dependabot', []],
  ['repository-renovate-config', []],
  ['github-labels', []],
  ['github-format-check', []],
  ['github-required-check', []],
  ['github-workflow-hygiene', []]
]
const packFolder = (id) => join(catalogFolder, id, '1.0.0')
const packFile = (id, path) => readFileSync(join(packFolder(id), path), 'utf8')

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true, maxRetries: 5 })
  }
})

function temporaryFolder(name) {
  const folder = mkdtempSync(join(tmpdir(), `luna-governance-${name}-`))
  temporaryFolders.push(folder)
  return folder
}

function run(folder, command, args, options = {}) {
  const result = spawnSync(command, args, {
    cwd: folder,
    encoding: 'utf8',
    env: options.cleanEnv ?? { ...process.env, NO_COLOR: '1', ...options.env },
    input: options.input ?? '',
    shell: options.shell ?? false,
    timeout: 10 * minutes
  })
  if (result.error) {
    throw result.error
  }
  return {
    exitCode: result.status,
    output: `${result.stdout}${result.stderr}`
      .replace(/\u001b\[[0-9;]*m/g, '')
      .trim()
  }
}

function runOrFail(folder, command, args, options) {
  const result = run(folder, command, args, options)
  assert.equal(
    result.exitCode,
    0,
    `"${command} ${args.join(' ')}" failed:\n${result.output}`
  )
  return result
}

const git = (folder, ...args) => runOrFail(folder, 'git', args).output

function write(repository, path, content) {
  const target = join(repository, path)
  mkdirSync(dirname(target), { recursive: true })
  writeFileSync(target, content)
}

const read = (repository, path) => readFileSync(join(repository, path), 'utf8')

function zizmorCompleted(output) {
  return [...output.matchAll(/\bcompleted ([^\r\n]+)\r?$/gm)].map((match) =>
    match[1].replaceAll('\\', '/')
  )
}

function assertZizmorClean(result, inputs) {
  assert.equal(result.exitCode, 0, result.output)
  const count = /zizmor: no finding in ([1-9]\d*) file\(s\)\./.exec(
    result.output
  )
  assert.ok(count && Number(count[1]) >= inputs.length, result.output)
  const completed = zizmorCompleted(result.output)
  for (const input of inputs) {
    assert.ok(
      completed.includes(input),
      `${input} was not scanned:\n${result.output}`
    )
  }
}

// A folder with a Luna project and the catalog as its source. With "git" it
// is a Git repository as well.
function createRepository({ existing = new Map(), withGit = false } = {}) {
  const root = temporaryFolder('repository')
  const repository = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(repository)
  mkdirSync(profile)
  if (withGit) {
    git(repository, 'init', '--quiet', '--initial-branch', 'main')
    git(repository, 'config', 'user.name', 'Fixture')
    git(repository, 'config', 'user.email', 'fixture@example.com')
    git(repository, 'config', 'commit.gpgsign', 'false')
    git(repository, 'config', 'core.autocrlf', 'false')
    appendFileSync(
      join(repository, '.git', 'info', 'exclude'),
      `${catalogCopy}/\nlunapack.yml\nlunapack-lock.yml\n`
    )
  }
  // A local source must be inside the project.
  cpSync(catalogFolder, join(repository, catalogCopy), { recursive: true })
  for (const [path, content] of existing) {
    write(repository, path, content)
  }
  const runLuna = (...args) =>
    run(repository, luna, [...args, '--suppress-next-steps'], {
      env: { LUNAPACK_USER_PROFILE: profile }
    })
  for (const args of [
    ['init'],
    ['sources', 'add', 'local', 'catalog', catalogCopy]
  ]) {
    const result = runLuna(...args)
    assert.equal(result.exitCode, 0, result.output)
  }
  return { repository, runLuna }
}

const installArguments = (pack, parameters) => [
  'install',
  pack,
  ...lifecycle,
  ...parameters.flatMap((parameter) => ['--parameter', parameter])
]

function install(runLuna, pack, parameters = []) {
  const result = runLuna(...installArguments(pack, parameters))
  assert.equal(result.exitCode, 0, `Installing ${pack}:\n${result.output}`)
  return result
}

function uninstall(runLuna, pack) {
  const result = runLuna('uninstall', pack, ...lifecycle)
  assert.equal(result.exitCode, 0, `Uninstalling ${pack}:\n${result.output}`)
}

// The files of a repository that are not state of Luna, Git, or a tool.
function snapshot(repository, folder = '') {
  const ignored = new Set([
    '.git',
    '.tools',
    'node_modules',
    catalogCopy,
    'lunapack.yml',
    'lunapack-lock.yml',
    'package-lock.json'
  ])
  const files = new Map()
  for (const entry of readdirSync(join(repository, folder), {
    withFileTypes: true
  })) {
    const path = folder ? `${folder}/${entry.name}` : entry.name
    if (ignored.has(path)) {
      continue
    }
    if (entry.isDirectory()) {
      for (const [child, content] of snapshot(repository, path)) {
        files.set(child, content)
      }
    } else {
      files.set(path, read(repository, path))
    }
  }
  return files
}

// The targets of a pack and of the packs that it depends on, each with how
// Luna treats a file that is already there.
function targetsOf(id) {
  const root = latestReleases(releases).find((release) => release.id === id)
  assert.ok(root, `The catalog has no pack ${id}.`)
  const targets = new Map()
  for (const release of resolveGraph(releases, root)) {
    for (const file of release.managedFiles) {
      const strategy = file.strategy ?? {}
      targets.set(
        file.target,
        strategy.type === 'merge'
          ? `merge:${strategy.method}`
          : strategy.method === 'skip-if-exists'
            ? 'keep'
            : 'copy'
      )
    }
  }
  return targets
}

const existingContent = (path) =>
  path.endsWith('.json')
    ? '{\n  "existing": true\n}\n'
    : '# Existing content\nkeep this line\n'

function pwsh(repository, scriptPath, args = [], options = {}) {
  return run(
    repository,
    options.program ?? 'pwsh',
    ['-NoLogo', '-NoProfile', '-File', join(repository, scriptPath), ...args],
    options
  )
}

// actionlint and zizmor are downloaded once, by the script of the pack, and
// then copied into each repository that runs the script.
let toolFolder = null
function seedTools(repository) {
  if (!toolFolder) {
    const scratch = temporaryFolder('tools')
    cpSync(join(packFolder('github-workflow-hygiene'), 'targets'), scratch, {
      recursive: true
    })
    const result = pwsh(scratch, 'eng/github/workflow-hygiene.ps1')
    assert.equal(
      result.exitCode,
      0,
      `The workflow check of the pack did not pass on its own workflow:\n${result.output}`
    )
    assert.match(result.output, /downloading actionlint 1\.7\.12/)
    assert.match(result.output, /downloading zizmor 1\.33\.1/)
    toolFolder = join(scratch, '.tools')
  }
  cpSync(toolFolder, join(repository, '.tools'), { recursive: true })
}

// Downloads a file and stops when its checksum differs. A download that
// fails is tried three times, because one failed request must not fail the
// test. A wrong checksum is not tried again.
async function pinnedJson(address, checksum) {
  let content = null
  let failure = null
  for (let attempt = 1; attempt <= 3 && content === null; attempt += 1) {
    try {
      const response = await fetch(address, {
        signal: AbortSignal.timeout(60_000)
      })
      if (response.ok) {
        content = Buffer.from(await response.arrayBuffer())
      } else {
        failure = `${address} answered ${response.status}.`
      }
    } catch (error) {
      failure = `${address} could not be read: ${error.message}`
    }
    if (content === null && attempt < 3) {
      await new Promise((resolve) => setTimeout(resolve, attempt * 3000))
    }
  }
  assert.ok(content !== null, failure)
  assert.equal(
    createHash('sha256').update(content).digest('hex'),
    checksum,
    `The checksum of ${address} differs.`
  )
  return JSON.parse(content.toString('utf8'))
}

// The pull request titles that Dependabot writes for a commit prefix. A
// title is the prefix and a text that starts with "bump" or "update".
// Dependabot adds a colon to a prefix that ends with a letter, a digit, ")"
// or "]", and then a space. It decides from the commits of the repository
// whether the text starts with a capital letter, so both forms are here.
function dependabotTitles(prefix) {
  let start = prefix
  if (/[A-Za-z0-9)\]]$/.test(start)) {
    start += ':'
  }
  if (!start.endsWith(' ')) {
    start += ' '
  }
  return [
    'bump example from 1.2.3 to 1.2.4',
    'bump example from 1.2.3 to 1.2.4 in /src/web',
    'bump @example/package and other-package',
    'update example requirement from ^1.2.3 to ^2.0.0',
    'bump the npm-minor group with 3 updates',
    'bump the npm-patch group in /src/web with 1 update',
    'bump example in the npm-patch group',
    'bump the nuget-minor group across 2 directories with 3 updates',
    'bump actions/checkout from 4.2.2 to 5.0.0'
  ].flatMap((title) => [
    `${start}${title}`,
    `${start}${title[0].toUpperCase()}${title.slice(1)}`
  ])
}

// The pull request titles that Renovate writes for a configuration that
// extends "config:recommended" and ":semanticCommits". That preset sets the
// type "chore" for every package and "fix" for the packages of an
// application, and the rules of the configuration come after it. Renovate
// writes the whole title in lower case when the type has no capital letter,
// unless "commitMessageLowerCase" is "never".
function renovateTitles(configuration) {
  const rules = [
    { matchPackageNames: ['*'], semanticCommitType: 'chore' },
    { matchDepTypes: ['dependencies', 'require'], semanticCommitType: 'fix' },
    ...(configuration.packageRules ?? [])
  ].filter((rule) => rule.semanticCommitType)
  const top = configuration.semanticCommitType ?? 'chore'
  const typeOf = (dependencyType) =>
    rules
      .filter(
        (rule) =>
          rule.matchPackageNames?.includes('*') ||
          rule.matchDepTypes?.includes(dependencyType)
      )
      .at(-1).semanticCommitType
  const scope =
    'semanticCommitScope' in configuration
      ? configuration.semanticCommitScope
      : 'deps'
  const action = configuration.commitMessageAction ?? 'Update'
  const title = (type, subject) => {
    const text = `${type}${scope ? `(${scope})` : ''}: ${subject}`
    return /[A-Z]/.test(type) ||
      configuration.commitMessageLowerCase === 'never'
      ? text
      : text.toLowerCase()
  }
  return [
    ...['dependencies', 'devDependencies', 'action'].flatMap((dependencyType) =>
      [
        `${action} dependency example to v1.2.4`,
        `${action} dependency @example/package to v2`,
        `${action} npm minor`,
        `${action} github-actions digests`,
        `${action} actions/checkout action to v5`,
        `${action} dependency example to v1.2.4 [SECURITY]`,
        // Renovate has its own word for an update that pins a version.
        'Pin dependencies'
      ].map((subject) => title(typeOf(dependencyType), subject))
    ),
    // Lock file maintenance is no package, so no package rule matches it.
    title(top, 'Lock file maintenance')
  ]
}

describe('requirements', () => {
  it('has the Luna CLI and PowerShell in CI', () => {
    if (process.env.CI) {
      assert.ok(luna, 'Set LUNA_CLI to the Luna executable.')
      assert.ok(hasPwsh, 'The governance test needs PowerShell 7 (pwsh).')
    }
  })

  it('has every pack of this test in the catalog once', () => {
    for (const [id] of governancePacks) {
      assert.equal(
        releases.filter((release) => release.id === id).length,
        1,
        `${id} must have exactly one release.`
      )
    }
  })
})

describe('each pack on its own', () => {
  for (const [id, parameters] of governancePacks) {
    it(
      `${id} installs into an empty repository and uninstalls`,
      { skip },
      () => {
        const targets = targetsOf(id)
        const { repository, runLuna } = createRepository()
        install(runLuna, id, parameters)
        const installed = snapshot(repository)
        for (const path of targets.keys()) {
          assert.ok(installed.has(path), `${path} is missing after install.`)
        }
        assert.equal(
          installed.size,
          targets.size,
          [...installed.keys()].join(', ')
        )

        // A second install must not change any file, whatever its exit code.
        const state = read(repository, 'lunapack-lock.yml')
        runLuna(...installArguments(id, parameters))
        assert.deepEqual([...snapshot(repository)], [...installed])
        assert.equal(read(repository, 'lunapack-lock.yml'), state)

        uninstall(runLuna, id)
        // Luna keeps the file of a removed section, without the section.
        for (const [path, content] of snapshot(repository)) {
          assert.equal(targets.get(path), 'merge:section', `${path} is left.`)
          assert.equal(content.trim(), '', `${path} still has pack content.`)
        }
        assert.doesNotMatch(read(repository, 'lunapack.yml'), new RegExp(id))
      }
    )

    // The files that Luna keeps or merges into when they are already there.
    // A pack without such a file is part of the next test only.
    const targets = targetsOf(id)
    const existing = new Map(
      [...targets]
        .filter(([, strategy]) => strategy !== 'copy')
        .map(([path]) => [path, existingContent(path)])
    )
    if (existing.size === 0) {
      continue
    }
    it(`${id} keeps the files that a repository already has`, { skip }, () => {
      const { repository, runLuna } = createRepository({ existing })
      const before = snapshot(repository)
      install(runLuna, id, parameters)
      const installed = snapshot(repository)
      for (const [path, content] of existing) {
        if (targets.get(path) === 'keep') {
          assert.equal(installed.get(path), content, `${path} was changed.`)
        } else {
          assert.ok(
            installed.get(path).startsWith(content),
            `${path} lost its content.`
          )
          assert.match(installed.get(path), /BEGIN Lunapack/)
        }
      }
      runLuna(...installArguments(id, parameters))
      assert.deepEqual([...snapshot(repository)], [...installed])

      uninstall(runLuna, id)
      const removed = snapshot(repository)
      assert.deepEqual([...removed.keys()], [...before.keys()])
      for (const [path, content] of before) {
        assert.equal(removed.get(path).trimEnd(), content.trimEnd(), path)
      }
    })
  }

  it(
    'stops when a file that only the pack may write is already there',
    { skip },
    () => {
      for (const [id, parameters] of governancePacks) {
        const strict = [...targetsOf(id)].find(
          ([, strategy]) => strategy === 'copy'
        )
        if (!strict) {
          continue
        }
        const existing = new Map([[strict[0], 'content of the project\n']])
        const { repository, runLuna } = createRepository({ existing })
        const before = snapshot(repository)
        const result = runLuna(...installArguments(id, parameters))
        assert.notEqual(result.exitCode, 0, `${id} overwrote ${strict[0]}.`)
        assert.deepEqual([...snapshot(repository)], [...before], id)
      }
    }
  )
})

describe('the generated files', () => {
  it(
    'writes a valid Dependabot file for every choice of ecosystems',
    { skip },
    async () => {
      // The schema of SchemaStore, pinned to one commit of that repository.
      const schema = await pinnedJson(
        'https://raw.githubusercontent.com/SchemaStore/schemastore/aa428f6a0d322aff9ec6828c15bf5d42bd37f60f/src/schemas/json/dependabot-2.0.json',
        '891027089ecaeaf235ba78fa6ec255542a49465e6cb71ffb92606a2d9edbc1ea'
      )
      const ecosystems = ['github-actions', 'npm', 'nuget', 'docker']
      const { repository, runLuna } = createRepository()
      const path = '.github/dependabot.yml'
      // Every subset with at least one ecosystem, and the default.
      const choices = [null]
      for (let mask = 1; mask < 2 ** ecosystems.length; mask += 1) {
        choices.push(ecosystems.filter((_, index) => mask & (2 ** index)))
      }
      for (const choice of choices) {
        install(
          runLuna,
          'github-dependabot',
          (choice ?? []).map((name) => `ecosystems=${name}`)
        )
        const configuration = parseYaml(read(repository, path), path)
        const label = (choice ?? ['default']).join('+')
        assert.deepEqual(validate(schema, configuration), [], label)
        assert.deepEqual(
          configuration.updates.map((update) => update['package-ecosystem']),
          choice ?? ['github-actions'],
          label
        )
        for (const update of configuration.updates) {
          const name = update['package-ecosystem']
          assert.deepEqual(update.cooldown, { 'default-days': 5 }, label)
          assert.equal(update.schedule.interval, 'weekly')
          // No scope: repository-commitlint allows only the scopes that a
          // project selects.
          assert.deepEqual(update['commit-message'], {
            prefix:
              name === 'github-actions'
                ? 'ci: Dependencies:'
                : 'build: Dependencies:'
          })
          assert.deepEqual(update.groups, {
            [`${name}-minor`]: { 'update-types': ['minor'] },
            [`${name}-patch`]: { 'update-types': ['patch'] }
          })
        }
        uninstall(runLuna, 'github-dependabot')
        assert.ok(!existsSync(join(repository, path)))
      }
      assert.equal(choices.length, 16)

      // The check must be able to fail.
      const wrong = {
        version: 2,
        updates: [
          {
            'package-ecosystem': 'npm',
            directory: '/',
            cooldown: { 'default-days': 500, days: 5 }
          }
        ]
      }
      assert.equal(
        validate(schema, wrong).length,
        3,
        validate(schema, wrong).join('\n')
      )
    }
  )

  it(
    'writes a valid Renovate file with a release age of five days',
    { skip: false },
    async () => {
      // The schema that the npm package renovate 45.43.2 contains.
      const schema = await pinnedJson(
        'https://cdn.jsdelivr.net/npm/renovate@45.43.2/renovate-schema.json',
        '3c3bfe4b1f1bd290400c10ee7d5cf28024bfda6d98132927fa699d7c727c57cc'
      )
      const configuration = JSON.parse(
        packFile('repository-renovate-config', 'targets/renovate.json')
      )
      assert.deepEqual(validate(schema, configuration), [])
      assert.equal(configuration.minimumReleaseAge, '5 days')
      // Security updates do not wait.
      assert.equal(configuration.vulnerabilityAlerts.minimumReleaseAge, null)
      assert.ok(configuration.extends.includes('config:recommended'))
      assert.ok(
        configuration.extends.includes('helpers:pinGitHubActionDigests')
      )
      assert.ok(configuration.extends.includes(':semanticCommits'))
      assert.equal(configuration.lockFileMaintenance.enabled, true)
      assert.deepEqual(
        configuration.packageRules.map((rule) => rule.matchUpdateTypes),
        [undefined, ['minor'], ['patch'], ['digest', 'pinDigest']]
      )
      // Titles that the commit rules of repository-commitlint accept: the
      // type "build", no scope, and a subject that keeps its capital letter.
      assert.equal(configuration.semanticCommitType, 'build')
      assert.equal(configuration.semanticCommitScope, null)
      assert.equal(configuration.commitMessageAction, 'Update')
      assert.equal(configuration.commitMessageLowerCase, 'never')
      assert.deepEqual(
        (({ description, ...rule }) => rule)(configuration.packageRules[0]),
        { matchPackageNames: ['*'], semanticCommitType: 'build' }
      )

      // The check must be able to fail.
      const wrong = {
        ...configuration,
        minimumReleaseAge: 5,
        packageRules: [{ matchUpdateTypes: ['tiny'] }]
      }
      assert.equal(
        validate(schema, wrong).length,
        2,
        validate(schema, wrong).join('\n')
      )
    }
  )

  it(
    'writes a ruleset with the documented fields for every parameter value',
    { skip },
    () => {
      const path = '.github/rulesets/default-branch.json'
      const { repository, runLuna } = createRepository()
      const cases = [
        [[], {}],
        [['requiredApprovals=0'], { approvals: 0 }],
        [['requiredApprovals=2'], { approvals: 2 }],
        [['mergeMethod=merge'], { method: 'merge' }],
        [
          ['requiredApprovals=0', 'mergeMethod=merge'],
          { approvals: 0, method: 'merge' }
        ],
        [['requireCodeOwnerReview=true'], { owners: true }],
        [['requireUpToDate=false'], { upToDate: false }],
        [['requiredCheck=CI "gate" \\ all'], { check: 'CI "gate" \\ all' }]
      ]
      for (const [parameters, expected] of cases) {
        install(runLuna, 'github-ruleset', parameters)
        const ruleset = JSON.parse(read(repository, path))
        const label = parameters.join(' ') || 'default'
        const method = expected.method ?? 'squash'
        const approvals = expected.approvals ?? 1

        assert.deepEqual(
          Object.keys(ruleset),
          [
            'name',
            'target',
            'enforcement',
            'bypass_actors',
            'conditions',
            'rules'
          ],
          label
        )
        assert.equal(ruleset.name, 'Default branch protection')
        assert.equal(ruleset.target, 'branch')
        assert.equal(ruleset.enforcement, 'active')
        // Nobody bypasses the rules.
        assert.deepEqual(ruleset.bypass_actors, [])
        assert.deepEqual(ruleset.conditions, {
          ref_name: { include: ['~DEFAULT_BRANCH'], exclude: [] }
        })
        assert.deepEqual(
          ruleset.rules.map((rule) => rule.type),
          [
            'deletion',
            'non_fast_forward',
            ...(method === 'squash' ? ['required_linear_history'] : []),
            'pull_request',
            'required_status_checks'
          ],
          label
        )
        const rule = (type) =>
          ruleset.rules.find((entry) => entry.type === type).parameters
        assert.deepEqual(
          rule('pull_request'),
          {
            allowed_merge_methods: [method],
            dismiss_stale_reviews_on_push: true,
            require_code_owner_review: expected.owners ?? false,
            require_last_push_approval: approvals > 0,
            required_approving_review_count: approvals,
            required_review_thread_resolution: true
          },
          label
        )
        assert.deepEqual(
          rule('required_status_checks'),
          {
            required_status_checks: [
              {
                context: expected.check ?? 'Required checks',
                integration_id: 15368
              }
            ],
            strict_required_status_checks_policy: expected.upToDate ?? true
          },
          label
        )
        uninstall(runLuna, 'github-ruleset')
      }
    }
  )

  it(
    'warns in the CODEOWNERS file itself that its rule wins over earlier rules',
    { skip },
    () => {
      const earlier = '/docs/ @example-org/writers'
      const { repository, runLuna } = createRepository({
        existing: new Map([['.github/CODEOWNERS', `${earlier}\n`]])
      })
      install(runLuna, 'repository-codeowners', [
        'defaultOwner=@example-org/maintainers'
      ])
      const lines = read(repository, '.github/CODEOWNERS').split(/\r?\n/)
      // The section is below the rule that was there, so its "*" line is
      // the last line that matches a file in docs.
      const rule = lines.indexOf('* @example-org/maintainers')
      assert.ok(lines.indexOf(earlier) >= 0)
      assert.ok(rule > lines.indexOf(earlier), lines.join('\n'))
      const begin = lines.indexOf('# BEGIN Lunapack code owners')
      const warning = lines.findIndex((line) =>
        line.startsWith('# Warning: when this section is below other rules')
      )
      assert.ok(begin >= 0 && begin < warning && warning < rule)
      assert.match(
        lines.slice(warning, warning + 4).join(' '),
        /Move the whole section, from the BEGIN # line to the END line, to the top of the file/
      )
      // The examples and the warning are comments, so the section has one
      // rule.
      assert.deepEqual(
        lines
          .slice(begin)
          .filter((line) => line !== '' && !line.startsWith('#')),
        ['* @example-org/maintainers']
      )
    }
  )

  it(
    'requires the check that the gate workflow reports',
    { skip: false },
    () => {
      const workflow = parseYaml(
        packFile(
          'github-required-check',
          'targets/.github/workflows/required-check.yml'
        ),
        'required-check.yml'
      )
      const jobs = Object.values(workflow.jobs)
      assert.equal(jobs.length, 1)
      const manifest = parseYaml(
        packFile('github-ruleset', 'pack.yml'),
        'pack.yml'
      )
      const required = manifest.parameters.requiredCheck.default
      assert.equal(jobs[0].name, required)
      assert.equal(jobs[0].steps.at(-1).env.GATE_CHECK_NAME, required)
      // A merge queue gets the same check, for the commit of the merge group.
      assert.ok('merge_group' in workflow.on)
      assert.equal(
        jobs[0].steps.at(-1).env.HEAD_SHA,
        '${{ github.event.merge_group.head_sha || github.event.pull_request.head.sha }}'
      )
      // Two merge groups must not cancel the gate of each other.
      assert.equal(
        workflow.concurrency.group,
        'required-check-${{ github.event.pull_request.number || github.ref }}'
      )
      assert.match(
        packFile('github-required-check', 'instructions/install.md'),
        new RegExp(`\`${required}\``)
      )
    }
  )

  it(
    'has every label that the other packs put on issues and pull requests',
    { skip: false },
    () => {
      const labels = JSON.parse(
        packFile('github-labels', 'targets/.github/labels.json')
      )
      const names = labels.map((label) => label.name)
      assert.equal(
        new Set(names.map((name) => name.toLowerCase())).size,
        names.length
      )
      for (const label of labels) {
        assert.deepEqual(Object.keys(label), ['name', 'color', 'description'])
        assert.match(label.color, /^[0-9a-f]{6}$/)
        assert.ok(
          label.description.length > 0 && label.description.length <= 100
        )
      }
      // The issue forms of github-issue-forms.
      const forms = join(
        catalogFolder,
        'github-issue-forms/1.0.0/targets/.github/ISSUE_TEMPLATE'
      )
      const used = readdirSync(forms).flatMap((file) =>
        [
          ...readFileSync(join(forms, file), 'utf8').matchAll(
            /^labels: \[(.*)\]$/gm
          )
        ]
          .flatMap((match) => match[1].split(','))
          .map((name) => name.trim())
      )
      assert.deepEqual(used.sort(), ['bug', 'enhancement'])
      // Renovate, and Dependabot without a "labels" setting.
      const renovate = JSON.parse(
        packFile('repository-renovate-config', 'targets/renovate.json')
      )
      used.push(
        'dependencies',
        ...renovate.labels,
        ...renovate.vulnerabilityAlerts.labels
      )
      for (const name of used) {
        assert.ok(names.includes(name), `labels.json has no label ${name}.`)
      }
      assert.doesNotMatch(
        packFile('github-dependabot', 'targets/.github/dependabot.yml'),
        /^\s*labels:/m
      )
    }
  )
})

describe('the workflows', () => {
  const own = [
    ['github-format-check', 'format-check.yml', { contents: 'read' }],
    [
      'github-required-check',
      'required-check.yml',
      { contents: 'read', actions: 'read', checks: 'read', statuses: 'read' }
    ],
    ['github-workflow-hygiene', 'workflow-hygiene.yml', { contents: 'read' }]
  ]

  for (const [id, file, permissions] of own) {
    it(
      `${id} has a workflow with least privilege and pinned actions`,
      { skip: false },
      () => {
        const text = packFile(id, `targets/.github/workflows/${file}`)
        const workflow = parseYaml(text, file)
        assert.equal(typeof workflow.name, 'string')
        assert.ok('pull_request' in workflow.on)
        // Neither trigger may run code of a pull request with more rights.
        assert.ok(!('pull_request_target' in workflow.on))
        assert.ok(!('workflow_run' in workflow.on))
        assert.deepEqual(workflow.permissions, permissions)
        assert.equal(workflow.concurrency['cancel-in-progress'], true)
        const jobs = Object.values(workflow.jobs)
        assert.equal(jobs.length, 1)
        for (const job of jobs) {
          assert.equal(typeof job.name, 'string')
          assert.equal(job['runs-on'], 'ubuntu-latest')
          assert.ok(job['timeout-minutes'] > 0)
          assert.equal(job.permissions, undefined)
          for (const step of job.steps) {
            assert.ok(step.uses || step.run, 'A step does nothing.')
            // No value of the event reaches a shell command.
            assert.doesNotMatch(String(step.run ?? ''), /\$\{\{/)
          }
          const checkout = job.steps.find((step) =>
            String(step.uses).startsWith('actions/checkout@')
          )
          assert.equal(checkout.with['persist-credentials'], false)
        }
        const uses = text.match(/^\s*uses:.*$/gm) ?? []
        assert.ok(uses.length > 0)
        for (const line of uses) {
          assert.match(
            line,
            /uses: [\w.-]+\/[\w./-]+@[0-9a-f]{40} # v\d+\.\d+\.\d+$/
          )
        }
      }
    )
  }

  // The workflow and action files that the newest release of each pack
  // installs. A file that is a template is rendered by an install.
  function installCatalogWorkflows() {
    const { repository, runLuna } = createRepository()
    install(runLuna, 'github-workflow-hygiene')
    rmSync(join(repository, '.github/workflows/workflow-hygiene.yml'))
    const staged = new Map()
    for (const release of latestReleases(releases)) {
      const files = release.managedFiles.filter(
        (file) =>
          file.source && /^\.github\/(workflows|actions)\//.test(file.target)
      )
      if (files.length === 0) {
        continue
      }
      let rendered = null
      if (files.some((file) => file.template)) {
        const required = Object.entries(release.parameters ?? {}).filter(
          ([, declaration]) =>
            declaration.required && declaration.default === undefined
        )
        assert.deepEqual(
          required,
          [],
          `${release.id} needs parameters. Add them to this test.`
        )
        const scratch = createRepository()
        install(scratch.runLuna, release.id)
        rendered = scratch.repository
      }
      for (const file of files) {
        const workflow = /^\.github\/workflows\/([^/]+\.ya?ml)$/.exec(
          file.target
        )
        const action = /^\.github\/actions\/(.+\/action\.ya?ml)$/.exec(
          file.target
        )
        assert.ok(workflow || action, `Unexpected GitHub file: ${file.target}`)
        const path = workflow
          ? `.github/workflows/${release.id}--${workflow[1]}`
          : `.github/actions/${release.id}/${action[1]}`
        const source = rendered
          ? join(rendered, file.target)
          : join(catalogFolder, release.id, release.version, file.source)
        write(repository, path, readFileSync(source))
        staged.set(`${release.id}: ${file.target}`, path)
      }
    }
    // The local source is fixture setup, not an installed action. The script
    // discovers action manifests throughout the workspace, including this copy.
    rmSync(join(repository, catalogCopy), { recursive: true, force: true })
    return { repository, staged }
  }

  it(
    'lints catalog workflows and checks pins in both workflows and action manifests',
    { skip },
    () => {
      const { repository, staged } = installCatalogWorkflows()
      for (const [id, file] of own) {
        assert.ok(staged.has(`${id}: .github/workflows/${file}`), id)
      }
      const workflows = [...staged.values()].filter((path) =>
        path.startsWith('.github/workflows/')
      )
      assert.ok(workflows.length >= 12)
      for (const id of ['security-container-scan', 'security-sbom-artifact']) {
        assert.ok(staged.has(`${id}: .github/actions/${id}/action.yml`), id)
      }
      seedTools(repository)
      const result = pwsh(repository, 'eng/github/workflow-hygiene.ps1', [
        '-Only',
        'pins,actionlint'
      ])
      assert.equal(result.exitCode, 0, result.output)
      assert.match(
        result.output,
        new RegExp(`pins: every action in ${staged.size} file\\(s\\) is pinned`)
      )
      assert.match(
        result.output,
        new RegExp(
          `actionlint: no finding in ${workflows.length} workflow file`
        )
      )
    }
  )

  // What zizmor reports, with the configuration of the pack, in the
  // workflows of packs that were released before github-workflow-hygiene.
  // A released version does not change, so these stay until a new version
  // of each pack. The page of github-workflow-hygiene lists them, with the
  // entries that hide them in a project. Every other workflow of the
  // catalog must be without a finding.
  const knownZizmorFindings = [
    [
      'github-acr-publish-workflow',
      'publish-lunapacks-acr.yml',
      'adhoc-packages'
    ],
    ['github-acr-publish-workflow', 'publish-lunapacks-acr.yml', 'artipacked'],
    [
      'github-commitlint-workflow',
      'pull-request-validation.yml',
      'adhoc-packages'
    ],
    ['github-commitlint-workflow', 'pull-request-validation.yml', 'artipacked'],
    [
      'github-ghcr-publish-workflow',
      'publish-lunapacks-ghcr.yml',
      'adhoc-packages'
    ],
    [
      'github-ghcr-publish-workflow',
      'publish-lunapacks-ghcr.yml',
      'artipacked'
    ],
    [
      'github-oci-publish-workflow',
      'publish-lunapacks-oci.yml',
      'adhoc-packages'
    ],
    ['github-oci-publish-workflow', 'publish-lunapacks-oci.yml', 'artipacked'],
    [
      'github-pull-request-gate-workflow',
      'pull-request-check-gate.yml',
      'artipacked'
    ]
  ]

  // Runs the zizmor that the script downloaded, with the options of the
  // script, and returns one line for each finding.
  function zizmorFindings(repository, inputs) {
    const folder = '.github/workflows'
    const files =
      inputs ??
      readdirSync(join(repository, folder))
        .sort()
        .map((name) => `${folder}/${name}`)
    const result = run(
      repository,
      join(
        repository,
        '.tools/zizmor/1.33.1',
        process.platform === 'win32' ? 'zizmor.exe' : 'zizmor'
      ),
      [
        '--offline',
        '--no-progress',
        '--color',
        'never',
        '--config',
        '.github/zizmor.yml',
        '--format',
        'json',
        ...files
      ]
    )
    // zizmor ends with 10 or more for a finding.
    assert.ok(
      result.exitCode === 0 || result.exitCode >= 10,
      `zizmor could not run:\n${result.output}`
    )
    const start = result.output.indexOf('[')
    return JSON.parse(
      result.output.slice(start, result.output.lastIndexOf(']') + 1)
    )
      .filter((finding) => !finding.ignored)
      .map((finding) => {
        const place =
          finding.locations.find(
            (location) => location.symbolic.kind === 'Primary'
          ) ?? finding.locations[0]
        const path = place.symbolic.key.Local.verbatim_path
        return `${path.replaceAll('\\', '/').replace(`${folder}/`, '')}: ${finding.ident}`
      })
      .sort()
  }

  it(
    'finds with zizmor only the listed findings in catalog workflows and actions',
    { skip },
    () => {
      const { repository, staged } = installCatalogWorkflows()
      const inputs = [...staged.values()]
      seedTools(repository)
      // A new finding fails this test, and so does a listed finding that is
      // gone. Remove the entry then, here and on the page of the pack.
      assert.deepEqual(
        zizmorFindings(repository, inputs),
        knownZizmorFindings
          .map(([id, file, rule]) => `${id}--${file}: ${rule}`)
          .sort()
      )
      // The workflows of the packs of this test and of the security
      // workflow packs are part of the run, and none of them is listed.
      const clean = [
        ...own.map(([id]) => id),
        'github-gitleaks-workflow',
        'github-dependency-scan-workflow',
        'github-license-check-workflow'
      ]
      for (const id of clean) {
        assert.ok(
          [...staged.keys()].some((name) => name.startsWith(`${id}: `)),
          `${id} has no workflow in this run.`
        )
        assert.ok(
          !knownZizmorFindings.some(([listed]) => listed === id),
          `${id} must have no finding.`
        )
      }
      // Every listed pack was released before this test.
      for (const [id, file] of knownZizmorFindings) {
        assert.ok(staged.has(`${id}: .github/workflows/${file}`), id)
      }
      // The script reports them as findings, not as a check that failed.
      const result = pwsh(repository, 'eng/github/workflow-hygiene.ps1', [
        '-Only',
        'zizmor'
      ])
      assert.equal(result.exitCode, 1, result.output)
      assert.match(result.output, /zizmor: reported the findings above/)
      assert.deepEqual(zizmorCompleted(result.output).sort(), inputs.sort())
    }
  )

  it(
    'has entries on its page that hide exactly the listed findings in a project',
    { skip },
    () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, 'github-workflow-hygiene')
      rmSync(join(repository, catalogCopy), { recursive: true, force: true })
      // The five workflows at the paths where their packs install them.
      const scratch = installCatalogWorkflows()
      const files = [
        ...new Set(knownZizmorFindings.map(([id, file]) => `${id}--${file}`))
      ]
      assert.equal(files.length, 5)
      for (const file of files) {
        copyFileSync(
          join(scratch.repository, '.github/workflows', file),
          join(repository, '.github/workflows', file.split('--')[1])
        )
      }
      seedTools(repository)
      const script = 'eng/github/workflow-hygiene.ps1'
      let result = pwsh(repository, script, ['-Only', 'zizmor'])
      assert.equal(result.exitCode, 1, result.output)
      assert.deepEqual(
        zizmorFindings(repository),
        knownZizmorFindings.map(([, file, rule]) => `${file}: ${rule}`).sort()
      )

      // The page names every listed finding with its pack.
      const page = readFileSync(
        join(
          testFolder,
          '../../../docs/developer/packs/reference/packs/github-workflow-hygiene.md'
        ),
        'utf8'
      )
      for (const [id, file, rule] of knownZizmorFindings) {
        const row = page
          .split('\n')
          .find((line) => line.includes(`\`${id}\``) && line.includes(file))
        assert.ok(row, `The page has no row for ${id}.`)
        assert.ok(
          row.includes(`\`${rule}\``),
          `${id}: ${rule} is not on the page.`
        )
      }
      // The entries on the page go below "rules:" of the configuration.
      const entries = /```yaml\n(rules:\n(?: {2}.*\n)+)```/.exec(page)
      assert.ok(entries, 'The page has no entries for the configuration.')
      const configuration = read(repository, '.github/zizmor.yml')
      assert.equal(configuration.match(/^rules:$/gm).length, 1)
      write(
        repository,
        '.github/zizmor.yml',
        `${configuration.trimEnd()}\n${entries[1].replace('rules:\n', '')}`
      )
      result = pwsh(repository, script, ['-Only', 'zizmor'])
      const inputs = readdirSync(join(repository, '.github/workflows')).map(
        (file) => `.github/workflows/${file}`
      )
      assertZizmorClean(result, inputs)
      assert.deepEqual(zizmorFindings(repository), [])

      // The entries hide nothing else: another finding in a listed file,
      // and a listed finding in another file, are still reported.
      const gate = '.github/workflows/pull-request-check-gate.yml'
      write(repository, '.github/workflows/copy.yml', read(repository, gate))
      assert.deepEqual(zizmorFindings(repository), ['copy.yml: artipacked'])
      rmSync(join(repository, '.github/workflows/copy.yml'))
      write(
        repository,
        gate,
        `${read(repository, gate).trimEnd()}\n\n      - name: Planted\n        run: echo "\${{ github.event.pull_request.title }}"\n`
      )
      assert.deepEqual(zizmorFindings(repository), [
        'pull-request-check-gate.yml: template-injection'
      ])
    }
  )
  it(
    'reports an action that is not pinned to a full commit SHA',
    { skip: skipScripts },
    () => {
      const repository = temporaryFolder('pins')
      cpSync(
        join(packFolder('github-workflow-hygiene'), 'targets/eng'),
        join(repository, 'eng'),
        {
          recursive: true
        }
      )
      const sha = 'a'.repeat(40)
      const check = (uses) => {
        write(
          repository,
          '.github/workflows/sample.yml',
          `name: Sample\non:\n  pull_request:\njobs:\n  sample:\n    runs-on: ubuntu-latest\n    steps:\n      - name: Step\n        uses: ${uses}\n`
        )
        return pwsh(repository, 'eng/github/workflow-hygiene.ps1', [
          '-Only',
          'pins'
        ])
      }
      for (const uses of [
        // Not pinned at all, pinned to a tag, to a branch, and to a short SHA.
        'actions/checkout',
        'actions/checkout@v4',
        'example-org/example-action@v1.2.3',
        'example-org/example-action@main',
        `example-org/example-action@${sha.slice(0, 7)}`,
        `"example-org/example-action@v1" # ${sha}`,
        'example-org/workflows/.github/workflows/build.yml@v2',
        'docker://alpine:3.20'
      ]) {
        const result = check(uses)
        assert.equal(result.exitCode, 1, `${uses} passed:\n${result.output}`)
        assert.match(result.output, /sample\.yml:9: .* is not pinned to a/)
      }
      for (const uses of [
        `actions/checkout@${sha} # v4.0.0`,
        `'example-org/example-action/path@${sha}'`,
        `example-org/workflows/.github/workflows/build.yml@${sha}`,
        './.github/actions/local',
        `docker://alpine@sha256:${'b'.repeat(64)}`
      ]) {
        const result = check(uses)
        assert.equal(result.exitCode, 0, `${uses} failed:\n${result.output}`)
      }
      // An action file is checked as well, in whatever folder it is.
      check(`actions/checkout@${sha}`)
      const composite = (uses) =>
        `name: Sample\nruns:\n  using: composite\n  steps:\n    - uses: ${uses}\n`
      for (const path of [
        '.github/actions/sample/action.yml',
        'tools/build/action.yml',
        'action.yaml'
      ]) {
        write(repository, path, composite('example-org/example-action@v1'))
        let result = pwsh(repository, 'eng/github/workflow-hygiene.ps1', [
          '-Only',
          'pins'
        ])
        assert.equal(result.exitCode, 1, result.output)
        assert.ok(result.output.includes(`${path}:5: `), result.output)
        write(repository, path, composite(`example-org/example-action@${sha}`))
        result = pwsh(repository, 'eng/github/workflow-hygiene.ps1', [
          '-Only',
          'pins'
        ])
        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /every action in 2 file\(s\) is pinned/)
        rmSync(join(repository, path))
      }
      // The folders of Git, of the downloaded tools, and of Node.js packages
      // are not searched.
      for (const folder of ['.git', '.tools', 'node_modules/example']) {
        write(
          repository,
          `${folder}/action.yml`,
          composite('example-org/example-action@v1')
        )
      }
      assert.equal(check(`actions/checkout@${sha}`).exitCode, 0)
    }
  )

  it(
    'reports an unpinned action or image in every way to write it',
    { skip: skipScripts },
    () => {
      const repository = temporaryFolder('pin-forms')
      cpSync(
        join(packFolder('github-workflow-hygiene'), 'targets/eng'),
        join(repository, 'eng'),
        { recursive: true }
      )
      const sha = 'a'.repeat(40)
      const digest = `sha256:${'b'.repeat(64)}`
      const head = 'name: Sample\non:\n  pull_request:\njobs:\n'
      const job = '  sample:\n    runs-on: ubuntu-latest\n'
      const steps = `${job}    steps:\n`
      const pinned = `      - uses: actions/checkout@${sha}\n`
      const check = (body, path = '.github/workflows/sample.yml') => {
        write(repository, path, path.includes('workflows') ? head + body : body)
        const result = pwsh(repository, 'eng/github/workflow-hygiene.ps1', [
          '-Only',
          'pins'
        ])
        rmSync(join(repository, path))
        return result
      }
      // Each entry is a name, the text below "jobs:", and the lines of the
      // file that the check must report.
      const unpinned = [
        [
          'a step in flow style',
          `${steps}      - { uses: actions/checkout@v4 }\n`,
          [8]
        ],
        [
          'a step in flow style with other keys',
          `${steps}      - { name: Step, "uses": 'actions/checkout@v4', with: { ref: main } }\n`,
          [8]
        ],
        [
          'steps as a list in flow style',
          `${job}    steps: [{ uses: actions/checkout@${sha} }, { uses: example-org/example-action@v1 }]\n`,
          [7]
        ],
        [
          'a job in flow style that calls a workflow',
          '  sample: { uses: example-org/workflows/.github/workflows/build.yml@v2 }\n',
          [5]
        ],
        [
          'all jobs in flow style',
          `  { sample: { runs-on: ubuntu-latest, steps: [ { uses: actions/checkout@v4 } ] } }\n`,
          [5]
        ],
        [
          'a flow mapping over several lines',
          `${steps}      - {\n          name: Step,\n          uses: actions/checkout@v4\n        }\n${pinned}`,
          [10]
        ],
        [
          'a second key on a later line of a flow mapping',
          `${steps}      - { name: Step,\n          with: { ref: main }, uses: actions/checkout@v4 }\n`,
          [9]
        ],
        [
          'a key in double quotes',
          `${steps}      - "uses": actions/checkout@v4\n`,
          [8]
        ],
        [
          'a key in single quotes with a space before the colon',
          `${steps}      - name: Step\n        'uses' : actions/checkout@v4\n`,
          [9]
        ],
        [
          'a value on the next line',
          `${steps}      - uses:\n          actions/checkout@v4\n`,
          [8]
        ],
        [
          'a value in a block',
          `${steps}      - uses: >-\n          actions/checkout@v4\n`,
          [8]
        ],
        [
          'a value behind an anchor',
          `${steps}      - uses: &checkout actions/checkout@v4\n`,
          [8]
        ],
        [
          'a step after a block of shell commands',
          `${steps}      - run: |\n          echo one\n\n          echo two\n      - uses: actions/checkout@v4\n`,
          [12]
        ],
        [
          'a container in the short form',
          `${job}    container: node:22\n    steps:\n${pinned}`,
          [7]
        ],
        [
          'a container with an image',
          `${job}    container:\n      image: "node:22"\n      options: --cpus 1\n    steps:\n${pinned}`,
          [8]
        ],
        [
          'a container in flow style',
          `${job}    container: { image: node:22, options: --cpus 1 }\n    steps:\n${pinned}`,
          [7]
        ],
        [
          'a container with a tag and no digest',
          `${job}    container:\n      image: ghcr.io/example-org/build:1.2.3\n    steps:\n${pinned}`,
          [8]
        ],
        [
          'a service',
          `${job}    services:\n      database:\n        image: postgres:17\n      cache:\n        image: redis:8\n    steps:\n${pinned}`,
          [9, 11]
        ],
        [
          'a service in flow style',
          `${job}    services:\n      database: { image: postgres:17 }\n    steps:\n${pinned}`,
          [8]
        ],
        [
          'all services in flow style',
          `${job}    services: { database: { "image": postgres:17 } }\n    steps:\n${pinned}`,
          [7]
        ],
        [
          'a job in flow style with a container',
          `  sample: { runs-on: ubuntu-latest, container: node:22, steps: [ { run: "true" } ] }\n`,
          [5]
        ]
      ]
      for (const [name, body, lines] of unpinned) {
        const result = check(body)
        assert.equal(result.exitCode, 1, `${name} passed:\n${result.output}`)
        assert.deepEqual(
          [...result.output.matchAll(/^.*sample\.yml:(\d+): /gm)].map((match) =>
            Number(match[1])
          ),
          lines,
          `${name}:\n${result.output}`
        )
        assert.match(
          result.output,
          new RegExp(`pins: ${lines.length} action\\(s\\) or image\\(s\\)`),
          name
        )
      }

      const accepted = [
        [
          'pinned steps in flow style',
          `${steps}      - { uses: actions/checkout@${sha} } # v7.0.1\n      - { name: Step, "uses": 'example-org/example-action@${sha}' }\n`
        ],
        [
          'a pinned job in flow style',
          `  sample: { uses: example-org/workflows/.github/workflows/build.yml@${sha} }\n  local: { uses: ./.github/workflows/build.yml }\n`
        ],
        [
          'pinned images',
          `${job}    container:\n      image: node:22@${digest}\n    services:\n      database: { image: 'postgres@${digest}' }\n      cache:\n        image: ghcr.io/example-org/cache:1@${digest}\n    steps:\n${pinned}`
        ],
        [
          'a pinned container in the short form',
          `${job}    container: node@${digest}\n    steps:\n${pinned}`
        ],
        [
          // The text of a command is no key of the workflow.
          'the words in a block of shell commands',
          `${steps}      - name: Write a file\n        run: |\n          cat > step.yml <<'END'\n          - uses: actions/checkout@v4\n          container:\n            image: node:22\n          END\n\n          echo "uses: actions/checkout@v4"\n${pinned}      - run: >-\n          echo\n          uses: actions/checkout@v4\n      - name: Last\n        shell: bash\n        run: echo done\n`
        ],
        [
          'the same words in a comment and in a name',
          `${steps}      # - uses: actions/checkout@v4\n      - name: "This step uses: actions/checkout@v4"\n        uses: actions/checkout@${sha} # uses: actions/checkout@v4\n`
        ],
        [
          // An input of an action can have any name.
          'inputs with the names of the keys',
          `${steps}      - uses: example-org/example-action@${sha}\n        with:\n          image: node:22\n          uses: plain text\n        env:\n          image: node:22\n`
        ],
        [
          // The check cannot know the value of an expression.
          'an image from an expression',
          `  sample:\n    runs-on: ubuntu-latest\n    strategy:\n      matrix:\n        image: ['node:20@${digest}', 'node:22@${digest}']\n    container:\n      image: \${{ matrix.image }}\n    steps:\n${pinned}`
        ]
      ]
      for (const [name, body] of accepted) {
        const result = check(body)
        assert.equal(result.exitCode, 0, `${name} failed:\n${result.output}`)
      }

      // An action that runs in a container names its image in "runs".
      const action = (image) =>
        `name: Sample\nruns:\n  using: docker\n  image: ${image}\n`
      let result = check(action('docker://alpine:3.22'), 'tools/action.yml')
      assert.equal(result.exitCode, 1, result.output)
      assert.match(
        result.output,
        /tools\/action\.yml:4: .* not pinned to a digest/
      )
      for (const image of [`docker://alpine@${digest}`, 'Dockerfile']) {
        result = check(action(image), 'tools/action.yml')
        assert.equal(result.exitCode, 0, `${image}:\n${result.output}`)
      }
    }
  )

  it(
    'reports what actionlint and zizmor find, and a download with another checksum',
    { skip: skipScripts },
    () => {
      const repository = temporaryFolder('findings')
      cpSync(
        join(packFolder('github-workflow-hygiene'), 'targets'),
        repository,
        {
          recursive: true
        }
      )
      seedTools(repository)
      const script = 'eng/github/workflow-hygiene.ps1'
      const workflow = read(
        repository,
        '.github/workflows/workflow-hygiene.yml'
      )

      // A key that no workflow has.
      write(
        repository,
        '.github/workflows/broken.yml',
        workflow.replace('runs-on:', 'runs-in:')
      )
      let result = pwsh(repository, script, ['-Only', 'actionlint'])
      assert.equal(result.exitCode, 1, result.output)
      assert.match(result.output, /broken\.yml/)

      // A value of the event in a shell command.
      write(
        repository,
        '.github/workflows/broken.yml',
        workflow.replace(
          'run: ./eng/github/workflow-hygiene.ps1',
          'run: echo "${{ github.event.pull_request.title }}"'
        )
      )
      result = pwsh(repository, script, ['-Only', 'zizmor'])
      assert.equal(result.exitCode, 1, result.output)
      assert.match(result.output, /template-injection/)
      rmSync(join(repository, '.github/workflows/broken.yml'))

      // A cooldown of fewer days than the configuration asks for.
      write(
        repository,
        '.github/dependabot.yml',
        packFile('github-dependabot', 'targets/.github/dependabot.yml')
          .replace(/^\{\{~.*\n/gm, '')
          .replaceAll('default-days: 5', 'default-days: 4')
      )
      result = pwsh(repository, script, ['-Only', 'zizmor'])
      assert.equal(result.exitCode, 1, result.output)
      assert.match(result.output, /dependabot-cooldown/)
      rmSync(join(repository, '.github/dependabot.yml'))

      // A name that is not a check.
      result = pwsh(repository, script, ['-Only', 'pins,shellcheck'])
      assert.equal(result.exitCode, 2, result.output)

      // A checksum that differs stops the check, and the file is not kept.
      rmSync(join(repository, '.tools'), { recursive: true })
      write(
        repository,
        script,
        read(repository, script).replace(
          /(_amd64\.(?:zip|tar\.gz)'\s*= ')[0-9a-f]{8}/g,
          '$100000000'
        )
      )
      result = pwsh(repository, script, ['-Only', 'actionlint'])
      if (process.arch === 'x64') {
        assert.equal(result.exitCode, 2, result.output)
        assert.match(
          result.output,
          /SHA-256 checksum of actionlint_.* is [0-9a-f]{64}, and the pinned checksum is 00000000/
        )
        assert.ok(!existsSync(join(repository, '.tools/actionlint/1.7.12')))
      }
    }
  )
})

describe('the scripts that change GitHub settings', () => {
  const repositoryName = stubRepositoryName

  // A folder with the stand-in for gh, first on the PATH.
  const createStub = (state) => createGhStub(temporaryFolder('gh'), state)

  // Values of -Repository that must not become part of a command or of an
  // API address.
  const repositoryNamesThatAreNone = [
    'not a repository',
    'example',
    'example-org/example/extra',
    'example-org/',
    '/example',
    'example-org/..',
    '../example',
    './example',
    'example-org/.',
    'example-org/example?x=1',
    'example-org/exa mple'
  ]

  // The calls that would change something on GitHub.
  const changes = changingCalls

  function createProject(pack, parameters = []) {
    const { repository, runLuna } = createRepository()
    install(runLuna, pack, parameters)
    return repository
  }

  // A PATH without any gh, and the full path of pwsh to start it with.
  function withoutGh() {
    const program = run(tmpdir(), 'pwsh', [
      '-NoLogo',
      '-NoProfile',
      '-Command',
      '(Get-Process -Id $PID).Path'
    ]).output
    return {
      program,
      cleanEnv: {
        ...process.env,
        NO_COLOR: '1',
        PATH: temporaryFolder('empty'),
        Path: undefined
      }
    }
  }

  describe('apply-ruleset.ps1', () => {
    const script = 'eng/github/apply-ruleset.ps1'
    const file = '.github/rulesets/default-branch.json'

    it(
      'prints what it would create and changes nothing without -Apply',
      { skip },
      () => {
        const repository = createProject('github-ruleset')
        const stub = createStub()
        const result = pwsh(repository, script, [], { env: stub.env })
        assert.equal(result.exitCode, 1, result.output)
        assert.match(
          result.output,
          /example-org\/example has no ruleset named 'Default branch protection'/
        )
        assert.match(result.output, /"required_approving_review_count": 1/)
        assert.match(
          result.output,
          /this was a dry run, and nothing was changed/
        )
        // No workflow of this project reports the required check.
        assert.match(
          result.output,
          /warning: no workflow in \.github\/workflows has a job named 'Required checks'/
        )
        assert.deepEqual(changes(stub.calls()), [])
        assert.ok(stub.calls().length >= 3)
        assert.deepEqual(stub.state().rulesets, [])
      }
    )

    it(
      'creates the ruleset with -Apply, and then finds nothing to do',
      { skip },
      () => {
        const { repository, runLuna } = createRepository()
        install(runLuna, 'github-ruleset')
        install(runLuna, 'github-required-check')
        const stub = createStub()
        let result = pwsh(repository, script, ['-Apply'], { env: stub.env })
        assert.equal(result.exitCode, 0, result.output)
        assert.match(
          result.output,
          /created the ruleset 'Default branch protection' of example-org\/example/
        )
        assert.doesNotMatch(result.output, /warning/)
        const calls = changes(stub.calls())
        assert.equal(calls.length, 1)
        assert.deepEqual(calls[0].slice(0, 5), [
          'api',
          '--method',
          'POST',
          `repos/${repositoryName}/rulesets`,
          '--input'
        ])
        assert.equal(resolve(calls[0][5]), resolve(repository, file))
        assert.deepEqual(
          stub.state().rulesets.map(({ id, ...ruleset }) => ruleset),
          [JSON.parse(read(repository, file))]
        )

        // GitHub returns more properties than the file has. They are no
        // difference, so a second run changes nothing, with and without -Apply.
        for (const args of [[], ['-Apply']]) {
          stub.reset()
          result = pwsh(repository, script, args, { env: stub.env })
          assert.equal(result.exitCode, 0, result.output)
          assert.match(result.output, /matches the file\. Nothing to do\./)
          assert.deepEqual(changes(stub.calls()), [])
        }
        assert.equal(stub.state().rulesets.length, 1)
      }
    )

    it(
      'shows each difference and updates the ruleset that has the same name',
      { skip },
      () => {
        const repository = createProject('github-ruleset')
        const wanted = JSON.parse(read(repository, file))
        const remote = structuredClone(wanted)
        remote.id = 42
        remote.enforcement = 'disabled'
        remote.rules = remote.rules.filter((rule) => rule.type !== 'deletion')
        remote.rules.push({ type: 'required_signatures' })
        remote.rules.find(
          (rule) => rule.type === 'pull_request'
        ).parameters.required_approving_review_count = 2
        remote.rules.find(
          (rule) => rule.type === 'required_status_checks'
        ).parameters.required_status_checks = [
          { context: 'build', integration_id: 15368 }
        ]
        const other = {
          ...structuredClone(wanted),
          id: 7,
          name: 'Release branches'
        }
        const stub = createStub({ rulesets: [other, remote] })

        let result = pwsh(repository, script, [], { env: stub.env })
        assert.equal(result.exitCode, 1, result.output)
        for (const line of [
          '~ ruleset.enforcement: "disabled" -> "active"',
          '+ ruleset.rules[deletion]',
          '- ruleset.rules[required_signatures]',
          '~ ruleset.rules[pull_request].parameters.required_approving_review_count: 2 -> 1',
          '+ ruleset.rules[required_status_checks].parameters.required_status_checks[Required checks]',
          '- ruleset.rules[required_status_checks].parameters.required_status_checks[build]'
        ]) {
          assert.ok(
            result.output.includes(line),
            `${line} is missing:\n${result.output}`
          )
        }
        assert.equal(
          result.output.match(/^ {2}[+~-] ruleset/gm).length,
          6,
          result.output
        )
        assert.deepEqual(changes(stub.calls()), [])
        assert.equal(stub.state().rulesets[1].enforcement, 'disabled')

        stub.reset()
        result = pwsh(repository, script, ['-Apply'], { env: stub.env })
        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /updated the ruleset/)
        const calls = changes(stub.calls())
        assert.equal(calls.length, 1)
        assert.deepEqual(calls[0].slice(0, 4), [
          'api',
          '--method',
          'PUT',
          `repos/${repositoryName}/rulesets/42`
        ])
        // The other ruleset is untouched.
        assert.deepEqual(stub.state().rulesets[0], other)
        assert.deepEqual(stub.state().rulesets[1], { ...wanted, id: 42 })
      }
    )

    it('uses the repository that -Repository names', { skip }, () => {
      const repository = createProject('github-ruleset')
      const stub = createStub({ repository: 'example-org/other' })
      const result = pwsh(
        repository,
        script,
        ['-Repository', 'example-org/other'],
        {
          env: stub.env
        }
      )
      assert.equal(result.exitCode, 1, result.output)
      assert.ok(!stub.calls().some((args) => args[0] === 'repo'))
      assert.match(result.output, /example-org\/other has no ruleset/)
    })

    it(
      'ends with exit code 2 and changes nothing when it cannot run',
      { skip },
      () => {
        const repository = createProject('github-ruleset')
        const cases = [
          [{ signedIn: false }, ['-Apply'], /is not signed in/],
          [
            { admin: false },
            ['-Apply'],
            /has no admin rights on example-org\/example/
          ],
          [
            { readFails: true },
            [],
            /rulesets of example-org\/example could not be read/
          ],
          ...repositoryNamesThatAreNone.map((name) => [
            {},
            ['-Apply', '-Repository', name],
            /is not a repository in the form owner\/name/
          ]),
          [{}, ['-File', 'missing.json'], /does not exist/],
          [
            {
              rulesets: [1, 2].map((id) => ({
                id,
                name: 'Default branch protection',
                rules: []
              }))
            },
            ['-Apply'],
            /has 2 rulesets named/
          ]
        ]
        for (const [state, args, message] of cases) {
          const stub = createStub(state)
          const result = pwsh(repository, script, args, { env: stub.env })
          assert.equal(result.exitCode, 2, result.output)
          assert.match(result.output, message)
          assert.deepEqual(changes(stub.calls()), [], result.output)
        }

        write(repository, 'broken.json', '{ "name": ')
        const stub = createStub()
        let result = pwsh(
          repository,
          script,
          ['-File', join(repository, 'broken.json')],
          {
            env: stub.env
          }
        )
        assert.equal(result.exitCode, 2, result.output)
        assert.match(result.output, /is not valid JSON/)
        assert.deepEqual(stub.calls(), [])

        result = pwsh(repository, script, ['-Apply'], withoutGh())
        assert.equal(result.exitCode, 2, result.output)
        assert.match(result.output, /the GitHub CLI was not found/)
      }
    )
  })

  describe('sync-labels.ps1', () => {
    const script = 'eng/github/sync-labels.ps1'
    const remote = [
      // Same label, other case in the name and the color.
      {
        name: 'Bug',
        color: 'D73A4A',
        description: 'Something does not work as described.'
      },
      { name: 'enhancement', color: 'ffffff', description: 'Old text' },
      { name: 'wontfix', color: 'ffffff', description: 'Not in the file' }
    ]

    it(
      'prints the differences and changes nothing without -Apply',
      { skip },
      () => {
        const repository = createProject('github-labels')
        const stub = createStub({ labels: remote })
        for (const args of [[], ['-Prune']]) {
          stub.reset()
          const result = pwsh(repository, script, args, { env: stub.env })
          assert.equal(result.exitCode, 1, result.output)
          assert.match(result.output, /\+ create 'documentation' \(#0075ca\)/)
          assert.match(
            result.output,
            /~ update 'enhancement': color #ffffff -> #a2eeef, description 'Old text' -> 'A new feature or an improvement\.'/
          )
          assert.doesNotMatch(result.output, /'bug'|'Bug'/)
          assert.match(
            result.output,
            args.length === 0
              ? /= keep 'wontfix', which is not in the file/
              : /- delete 'wontfix', which is not in the file/
          )
          assert.match(
            result.output,
            args.length === 0
              ? /8 to create, 1 to update, 0 to delete/
              : /8 to create, 1 to update, 1 to delete/
          )
          assert.match(
            result.output,
            /this was a dry run, and nothing was changed/
          )
          assert.deepEqual(changes(stub.calls()), [])
          assert.deepEqual(stub.state().labels, remote)
        }
      }
    )

    it(
      'creates and updates with -Apply, and keeps labels that are not in the file',
      { skip },
      () => {
        const repository = createProject('github-labels')
        const wanted = JSON.parse(read(repository, '.github/labels.json'))
        const stub = createStub({ labels: remote })
        let result = pwsh(repository, script, ['-Apply'], { env: stub.env })
        assert.equal(result.exitCode, 0, result.output)
        assert.match(
          result.output,
          /created 8, updated 1, deleted 0 label\(s\)/
        )
        const calls = changes(stub.calls())
        // The name is the last argument, behind "--".
        assert.deepEqual(
          calls.map((args) => `${args[1]} ${args.at(-2)} ${args.at(-1)}`),
          [
            ...wanted
              .filter((label) => !['bug', 'enhancement'].includes(label.name))
              .map((label) => `create -- ${label.name}`),
            'edit -- enhancement'
          ]
        )
        assert.deepEqual(calls[0], [
          'label',
          'create',
          '--repo',
          repositoryName,
          '--color',
          '0075ca',
          '--description',
          'A change to the documentation.',
          '--',
          'documentation'
        ])
        const names = stub.state().labels.map((label) => label.name)
        assert.ok(names.includes('wontfix'))
        assert.equal(names.length, wanted.length + 1)

        // A second run has nothing to do.
        stub.reset()
        result = pwsh(repository, script, ['-Apply'], { env: stub.env })
        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /match the file\. Nothing to do\./)
        assert.deepEqual(changes(stub.calls()), [])

        // Only -Apply together with -Prune deletes.
        stub.reset()
        result = pwsh(repository, script, ['-Apply', '-Prune'], {
          env: stub.env
        })
        assert.equal(result.exitCode, 0, result.output)
        assert.deepEqual(changes(stub.calls()), [
          [
            'label',
            'delete',
            '--repo',
            repositoryName,
            '--yes',
            '--',
            'wontfix'
          ]
        ])
        assert.deepEqual(
          stub
            .state()
            .labels.map((label) => label.name.toLowerCase())
            .sort(),
          wanted.map((label) => label.name).sort()
        )
      }
    )

    it(
      'creates, updates, and deletes labels with names like options',
      { skip },
      () => {
        const repository = createProject('github-labels')
        const file = join(repository, 'labels.json')
        const label = (name, color, description) => ({
          name,
          color,
          description
        })
        // An empty description, and a description with quotes and spaces.
        const wanted = [
          label('--yes', 'ffffff', ''),
          label('-R', '000000', 'Says "no" to \\ and \'it\''),
          label('--repo=example-org/other', 'abcdef', '--force'),
          label('--', '123456', 'Two dashes')
        ]
        writeFileSync(file, JSON.stringify(wanted))
        const stub = createStub({
          labels: [
            label('--yes', '111111', 'Old text'),
            label('--help', 'ffffff', 'Not in the file'),
            label('-h', 'ffffff', 'Not in the file')
          ]
        })
        const args = ['-File', file, '-Repository', repositoryName]
        let result = pwsh(repository, script, args, { env: stub.env })
        assert.equal(result.exitCode, 1, result.output)
        assert.match(result.output, /3 to create, 1 to update, 0 to delete/)
        assert.deepEqual(changes(stub.calls()), [])

        stub.reset()
        result = pwsh(repository, script, [...args, '-Apply', '-Prune'], {
          env: stub.env
        })
        assert.equal(result.exitCode, 0, result.output)
        assert.match(
          result.output,
          /created 3, updated 1, deleted 2 label\(s\)/
        )
        const calls = changes(stub.calls())
        assert.deepEqual(
          calls.map((call) => [call[1], call.at(-2), call.at(-1)]),
          [
            ['create', '--', '-R'],
            ['create', '--', '--repo=example-org/other'],
            ['create', '--', '--'],
            ['edit', '--', '--yes'],
            ['delete', '--', '--help'],
            ['delete', '--', '-h']
          ]
        )
        // Every value arrives as it is in the file.
        assert.deepEqual(calls[0].slice(2, 8), [
          '--repo',
          repositoryName,
          '--color',
          '000000',
          '--description',
          'Says "no" to \\ and \'it\''
        ])
        assert.equal(calls[3][7], '')
        assert.deepEqual(
          [...stub.state().labels].sort((a, b) => a.name.localeCompare(b.name)),
          [...wanted].sort((a, b) => a.name.localeCompare(b.name))
        )

        stub.reset()
        result = pwsh(repository, script, [...args, '-Apply', '-Prune'], {
          env: stub.env
        })
        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /match the file\. Nothing to do\./)
      }
    )

    it(
      'ends with exit code 2 and changes nothing when it cannot run',
      { skip },
      () => {
        const repository = createProject('github-labels')
        for (const [state, message] of [
          [{ signedIn: false }, /is not signed in/],
          [
            { canWriteLabels: false },
            /change\(s\) failed\. Creating, editing, and deleting labels needs the Write role/
          ]
        ]) {
          const stub = createStub(state)
          const result = pwsh(repository, script, ['-Apply'], { env: stub.env })
          assert.equal(result.exitCode, 2, result.output)
          assert.match(result.output, message)
          assert.deepEqual(stub.state().labels, [])
        }

        const file = join(repository, 'labels.json')
        for (const [content, message] of [
          ['{}', /must be a JSON list/],
          [
            '[{"name":"a","color":"red","description":""}]',
            /is not six hexadecimal digits/
          ],
          [
            '[{"name":" a","color":"ffffff","description":""}]',
            /has a space at an end/
          ],
          [
            '[{"name":"a","color":"ffffff","description":""},{"name":"A","color":"ffffff","description":""}]',
            /more than once/
          ]
        ]) {
          writeFileSync(file, content)
          const stub = createStub()
          const result = pwsh(repository, script, ['-Apply', '-File', file], {
            env: stub.env
          })
          assert.equal(result.exitCode, 2, `${content}\n${result.output}`)
          assert.match(result.output, message)
          assert.deepEqual(stub.calls(), [])
        }

        // A repository name that is no "owner/name" reaches no command.
        for (const name of repositoryNamesThatAreNone) {
          const stub = createStub()
          const result = pwsh(
            repository,
            script,
            ['-Apply', '-Repository', name],
            { env: stub.env }
          )
          assert.equal(result.exitCode, 2, `${name}\n${result.output}`)
          assert.match(
            result.output,
            /is not a repository in the form owner\/name/
          )
          assert.deepEqual(
            stub.calls().filter((call) => call[0] !== 'auth'),
            [],
            name
          )
        }

        const result = pwsh(repository, script, ['-Apply'], withoutGh())
        assert.equal(result.exitCode, 2, result.output)
        assert.match(result.output, /the GitHub CLI was not found/)
      }
    )
  })

  it(
    'needs PowerShell 7.4, which passes every argument to gh as it is',
    { skip: false },
    () => {
      for (const [id, path] of [
        ['github-ruleset', 'targets/eng/github/apply-ruleset.ps1'],
        ['github-labels', 'targets/eng/github/sync-labels.ps1']
      ]) {
        assert.match(packFile(id, path), /^#requires -Version 7\.4\r?\n/)
      }
    }
  )

  it(
    'has no hook and no workflow that starts either script',
    { skip: false },
    () => {
      for (const id of ['github-ruleset', 'github-labels']) {
        const manifest = parseYaml(packFile(id, 'pack.yml'), 'pack.yml')
        for (const hooks of Object.values(manifest.hooks ?? {})) {
          assert.ok(
            hooks.every((hook) => hook.type === 'instruction'),
            id
          )
        }
        assert.ok(
          manifest.managedFiles.every(
            (file) =>
              !file.target.startsWith('.github/workflows/') &&
              !file.target.startsWith('.husky/')
          ),
          id
        )
      }
    }
  )
})

describe('the gate script of github-required-check', async () => {
  const scriptPath = join(
    packFolder('github-required-check'),
    'targets/.github/scripts/required-check.mjs'
  )
  const { createRequest, createSnapshot, evaluate, rateLimitWait, runGate } =
    await import(pathToFileURL(scriptPath))
  const self = { name: 'Required checks', checkRunId: '1' }
  let nextId = 10
  const checkRun = (name, conclusion, extra = {}) => ({
    id: (nextId += 1),
    name,
    status: conclusion ? 'completed' : 'in_progress',
    conclusion: conclusion ?? null,
    started_at: '2026-01-01T00:00:00Z',
    app: { id: 15368 },
    ...extra
  })
  const gate = () => checkRun(self.name, null, { id: 1 })

  // Runs the gate on a list of pictures, one for each look, with a clock
  // that only a wait moves on. The last picture stays.
  async function simulate(pictures, options = {}) {
    let time = 0
    let looks = 0
    const log = []
    const result = await runGate({
      snapshot: async () => {
        const picture = pictures[Math.min(looks, pictures.length - 1)]
        looks += 1
        return { self, statuses: [], ...picture }
      },
      sleep: async (milliseconds) => {
        time += milliseconds
      },
      now: () => time,
      log: (message) => log.push(message),
      settleMs: 60_000,
      pollMs: 20_000,
      timeoutMs: 600_000,
      ...options
    })
    return { ...result, looks, time, log: log.join('\n') }
  }

  it('passes when every other check succeeded', { skip: false }, async () => {
    const result = await simulate([
      {
        checkRuns: [
          gate(),
          checkRun('Build', 'success'),
          checkRun('Test', 'success')
        ]
      }
    ])
    assert.equal(result.outcome, 'success')
    // It waited for the picture to stay the same.
    assert.equal(result.time, 60_000)
    assert.match(result.log, /Every other check succeeded or was skipped/)
  })

  it(
    'fails at once when a check failed, was cancelled, or timed out',
    { skip: false },
    async () => {
      for (const conclusion of [
        'failure',
        'cancelled',
        'timed_out',
        'action_required',
        'stale',
        'startup_failure'
      ]) {
        const result = await simulate([
          {
            checkRuns: [
              gate(),
              checkRun('Build', 'success'),
              checkRun('Test', conclusion)
            ]
          }
        ])
        assert.equal(result.outcome, 'failure', conclusion)
        assert.equal(result.looks, 1)
        assert.deepEqual(result.failed, [`Test (${conclusion})`])
        assert.match(result.log, /These checks did not succeed/)
      }
    }
  )

  it(
    'passes checks that were skipped or are neutral',
    { skip: false },
    async () => {
      const result = await simulate([
        {
          checkRuns: [
            gate(),
            checkRun('Build', 'success'),
            checkRun('Deploy preview', 'skipped'),
            checkRun('Advice', 'neutral')
          ]
        }
      ])
      assert.equal(result.outcome, 'success')
      assert.equal(result.passed.length, 3)
    }
  )

  it(
    'passes a commit that has no other check, after the settle time',
    { skip: false },
    async () => {
      const result = await simulate([{ checkRuns: [gate()] }])
      assert.equal(result.outcome, 'success')
      assert.equal(result.time, 60_000)
      assert.match(result.log, /No other check reported for this commit/)
    }
  )

  it(
    'waits while a check runs, and fails when it runs too long',
    { skip: false },
    async () => {
      const running = {
        checkRuns: [
          gate(),
          checkRun('Build', null),
          checkRun('Lint', null, { status: 'queued' })
        ]
      }
      const done = {
        checkRuns: [
          gate(),
          checkRun('Build', 'success'),
          checkRun('Lint', 'success')
        ]
      }
      let result = await simulate([running, running, running, done])
      assert.equal(result.outcome, 'success')
      assert.equal(result.time, 3 * 20_000 + 60_000)
      assert.match(
        result.log,
        /Waiting for 2 check\(s\): Build \(in_progress\), Lint \(queued\)/
      )

      result = await simulate([running])
      assert.equal(result.outcome, 'timeout')
      assert.equal(result.time, 600_000)
      assert.deepEqual(result.pending.sort(), [
        'Build (in_progress)',
        'Lint (queued)'
      ])
      assert.match(result.log, /These checks did not finish in time/)
    }
  )

  it('counts a workflow that starts late', { skip: false }, async () => {
    const early = { checkRuns: [gate(), checkRun('Build', 'success')] }
    const late = { checkRuns: [...early.checkRuns, checkRun('Scan', null)] }
    const failed = {
      checkRuns: [...early.checkRuns, checkRun('Scan', 'failure')]
    }
    const passed = {
      checkRuns: [...early.checkRuns, checkRun('Scan', 'success')]
    }
    let result = await simulate([early, early, late, late, failed])
    assert.equal(result.outcome, 'failure')
    assert.deepEqual(result.failed, ['Scan (failure)'])

    // The settle time starts again when the picture changes.
    result = await simulate([early, early, late, passed])
    assert.equal(result.outcome, 'success')
    assert.equal(result.time, 3 * 20_000 + 60_000)
  })

  it(
    'takes the newest run of a job that ran again',
    { skip: false },
    async () => {
      const first = checkRun('Build', 'failure', {
        started_at: '2026-01-01T00:00:00Z'
      })
      const second = checkRun('Build', 'success', {
        started_at: '2026-01-01T00:05:00Z'
      })
      assert.equal(
        evaluate({ checkRuns: [second, first], self }).state,
        'success'
      )
      assert.equal(
        evaluate({ checkRuns: [first, second], self }).state,
        'success'
      )
      // A newer failure wins as well.
      const third = checkRun('Build', 'cancelled', {
        started_at: '2026-01-01T00:10:00Z'
      })
      assert.equal(
        evaluate({ checkRuns: [third, second, first], self }).state,
        'failure'
      )
    }
  )

  it('counts commit statuses', { skip: false }, async () => {
    const status = (context, state) => ({
      context,
      state,
      updated_at: '2026-01-01T00:00:00Z'
    })
    assert.equal(
      evaluate({ statuses: [status('ci/external', 'success')], self }).state,
      'success'
    )
    assert.equal(
      evaluate({ statuses: [status('ci/external', 'pending')], self }).state,
      'pending'
    )
    for (const state of ['failure', 'error']) {
      const result = evaluate({
        statuses: [status('ci/external', state)],
        self
      })
      assert.equal(result.state, 'failure')
      assert.deepEqual(result.failed, [`ci/external (${state})`])
    }
  })

  // A workflow run as GitHub lists it for a commit. Its jobs are check runs
  // in the check suite of the run.
  let nextRun = 500
  const workflowRun = (workflow, conclusion, extra = {}) => {
    const id = (nextRun += 1)
    return {
      id,
      name: workflow,
      workflow_id: 9000 + workflow.length * 97 + workflow.charCodeAt(0),
      check_suite_id: id + 10_000,
      event: 'pull_request',
      status: conclusion ? 'completed' : 'in_progress',
      conclusion: conclusion ?? null,
      created_at: '2026-01-01T00:00:00Z',
      ...extra
    }
  }
  const job = (run, name, conclusion, extra = {}) =>
    checkRun(name, conclusion, {
      check_suite: { id: run.check_suite_id },
      ...extra
    })
  // The gate with its own workflow run, as GitHub Actions starts it.
  const gateRun = workflowRun('Required check', null)
  const own = { runId: gateRun.id, checkRunId: '1' }
  const gateJob = () => job(gateRun, 'Required checks', null, { id: 1 })

  it(
    'fails when one of two workflows with the same job name failed',
    { skip: false },
    async () => {
      const first = workflowRun('Backend', 'failure')
      const second = workflowRun('Frontend', 'success')
      // The successful job started later. It must not hide the failed one.
      const failedJob = job(first, 'build', 'failure', {
        started_at: '2026-01-01T00:00:00Z'
      })
      const passedJob = job(second, 'build', 'success', {
        started_at: '2026-01-01T00:05:00Z'
      })
      for (const checkRuns of [
        [gateJob(), failedJob, passedJob],
        [gateJob(), passedJob, failedJob]
      ]) {
        const result = evaluate({
          checkRuns,
          workflowRuns: [gateRun, first, second],
          self: own
        })
        assert.equal(result.state, 'failure')
        assert.deepEqual(result.failed, ['Backend / build (failure)'])
        assert.deepEqual(result.passed, ['Frontend / build (success)'])
      }
      // The same holds without the list of workflow runs, because two
      // workflows have two check suites.
      assert.equal(
        evaluate({ checkRuns: [failedJob, passedJob], self }).state,
        'failure'
      )
      // And for a second app that reports a check of the same name.
      const foreign = checkRun('build', 'success', {
        app: { id: 77 },
        started_at: '2026-01-01T00:09:00Z'
      })
      assert.equal(
        evaluate({
          checkRuns: [gateJob(), failedJob, foreign],
          workflowRuns: [gateRun, first],
          self: own
        }).state,
        'failure'
      )
    }
  )

  it(
    'passes when the same job of the same workflow run ran again and succeeded',
    { skip: false },
    async () => {
      // After the job ran again, the workflow run is successful.
      const run = workflowRun('Backend', 'success', { run_attempt: 2 })
      const first = job(run, 'build', 'failure', {
        started_at: '2026-01-01T00:00:00Z'
      })
      const second = job(run, 'build', 'success', {
        started_at: '2026-01-01T00:05:00Z'
      })
      for (const checkRuns of [
        [gateJob(), first, second],
        [gateJob(), second, first]
      ]) {
        const result = evaluate({
          checkRuns,
          workflowRuns: [gateRun, run],
          self: own
        })
        assert.equal(result.state, 'success')
        assert.deepEqual(result.passed, ['Backend / build (success)'])
      }
      // While the job runs again, the gate waits.
      const again = job(run, 'build', null, {
        started_at: '2026-01-01T00:05:00Z'
      })
      assert.equal(
        evaluate({
          checkRuns: [gateJob(), first, again],
          workflowRuns: [gateRun, { ...run, status: 'in_progress' }],
          self: own
        }).state,
        'pending'
      )
    }
  )

  it(
    'counts only the newest run of a workflow that started again for the same event',
    { skip: false },
    async () => {
      // A pull request that was closed and opened again starts the workflow
      // a second time, and the first run is cancelled.
      const cancelled = workflowRun('Backend', 'cancelled', {
        created_at: '2026-01-01T00:00:00Z'
      })
      const newer = workflowRun('Backend', 'success', {
        workflow_id: cancelled.workflow_id,
        created_at: '2026-01-01T00:02:00Z'
      })
      const checkRuns = [
        gateJob(),
        job(cancelled, 'build', 'cancelled'),
        job(newer, 'build', 'success')
      ]
      let result = evaluate({
        checkRuns,
        workflowRuns: [gateRun, cancelled, newer],
        self: own
      })
      assert.equal(result.state, 'success')
      assert.deepEqual(result.passed, ['Backend / build (success)'])

      // A run of the same workflow for another event is not a newer attempt.
      result = evaluate({
        checkRuns,
        workflowRuns: [gateRun, { ...cancelled, event: 'push' }, newer],
        self: own
      })
      assert.equal(result.state, 'failure')
      assert.deepEqual(result.failed, ['Backend / build (cancelled)'])
    }
  )

  it(
    'waits for a workflow run that has no check run yet, also after the settle time',
    { skip: false },
    async () => {
      const done = workflowRun('Backend', 'success')
      const build = job(done, 'build', 'success')
      const late = workflowRun('Scan', null, { status: 'queued' })
      const waiting = {
        self: own,
        checkRuns: [gateJob(), build],
        workflowRuns: [gateRun, done, late]
      }
      const finished = (conclusion) => ({
        self: own,
        checkRuns: [gateJob(), build, job(late, 'scan', conclusion)],
        workflowRuns: [
          gateRun,
          done,
          { ...late, status: 'completed', conclusion }
        ]
      })
      // The queued run is listed for much longer than the settle time.
      const pictures = Array.from({ length: 12 }, () => waiting)
      let result = await simulate([...pictures, finished('failure')])
      assert.equal(result.outcome, 'failure')
      assert.deepEqual(result.failed, ['Scan / scan (failure)'])
      assert.match(
        result.log,
        /Waiting for 1 check\(s\): workflow Scan \(queued\)/
      )

      result = await simulate([...pictures, finished('success')])
      assert.equal(result.outcome, 'success')
      assert.equal(result.time, 12 * 20_000 + 60_000)

      // A run that never starts ends the gate with a timeout, not a pass.
      result = await simulate([waiting])
      assert.equal(result.outcome, 'timeout')
      assert.deepEqual(result.pending, ['workflow Scan (queued)'])

      // A workflow run that ended without a job, for example because its
      // file has an error, has no check run that could fail.
      for (const conclusion of ['startup_failure', 'failure', 'cancelled']) {
        result = evaluate({
          checkRuns: [gateJob(), build],
          workflowRuns: [
            gateRun,
            done,
            { ...late, status: 'completed', conclusion }
          ],
          self: own
        })
        assert.equal(result.state, 'failure', conclusion)
        assert.deepEqual(result.failed, [`workflow Scan (${conclusion})`])
      }
    }
  )

  it(
    'leaves out its own workflow, and no other check with the same name',
    { skip: false },
    async () => {
      // Its own check run, an earlier attempt of its own job that failed, and
      // an earlier run of its own workflow that was cancelled.
      const earlierAttempt = job(gateRun, 'Required checks', 'failure')
      const earlierRun = workflowRun('Required check', 'cancelled', {
        workflow_id: gateRun.workflow_id
      })
      const picture = {
        checkRuns: [
          gateJob(),
          earlierAttempt,
          job(earlierRun, 'Required checks', 'cancelled')
        ],
        workflowRuns: [gateRun, earlierRun],
        self: own
      }
      let result = evaluate(picture)
      assert.equal(result.state, 'success')
      assert.deepEqual(result.passed, [])
      // Also when the workflow does not pass the id of the check run.
      assert.equal(
        evaluate({ ...picture, self: { runId: gateRun.id } }).state,
        'success'
      )
      // And by the check run alone, when the job has another name.
      const renamed = checkRun('Gate', null, { id: 1 })
      assert.equal(evaluate({ checkRuns: [renamed], self }).state, 'success')
      assert.equal(evaluate({ checkRuns: [renamed] }).state, 'pending')

      // A job of the same name in another workflow counts.
      const other = workflowRun('Release', 'failure')
      result = evaluate({
        checkRuns: [gateJob(), job(other, 'Required checks', 'failure')],
        workflowRuns: [gateRun, other],
        self: own
      })
      assert.equal(result.state, 'failure')
      assert.deepEqual(result.failed, ['Release / Required checks (failure)'])

      // A check of the same name from another app counts as well.
      for (const [conclusion, state] of [
        ['failure', 'failure'],
        [null, 'pending'],
        ['success', 'success']
      ]) {
        result = evaluate({
          checkRuns: [
            gateJob(),
            checkRun('Required checks', conclusion, {
              app: { id: 77 },
              check_suite: { id: 31 }
            })
          ],
          workflowRuns: [gateRun],
          self: own
        })
        assert.equal(result.state, state)
      }

      // While GitHub does not list the run of the gate, the gate cannot tell
      // which checks are its own, and waits.
      result = evaluate({
        checkRuns: [gateJob()],
        workflowRuns: [],
        self: own
      })
      assert.equal(result.state, 'pending')
      assert.match(result.pending[0], /the workflow run of this job/)
    }
  )

  it(
    'looks less often after the first five minutes',
    { skip: false },
    async () => {
      const running = { checkRuns: [gate(), checkRun('Build', null)] }
      const result = await simulate([running], {
        pollMs: 20_000,
        slowPollMs: 60_000,
        timeoutMs: 15 * 60_000
      })
      assert.equal(result.outcome, 'timeout')
      assert.equal(result.time, 15 * 60_000)
      // 15 looks in the first five minutes, and one a minute after that.
      assert.equal(result.looks, 15 + 11)
      // Three requests for each look stay far below the 1000 requests that
      // the token of a workflow has in one hour.
      const hour = await simulate([running], { timeoutMs: 60 * 60_000 })
      assert.equal(hour.looks, 15 + 56)
      assert.ok(hour.looks * 3 <= 250)
    }
  )

  it(
    'reads every page of workflow runs, checks, and statuses',
    { skip: false },
    async () => {
      const paths = []
      const request = async (path) => {
        paths.push(path)
        const page = Number(/[?&]page=(\d+)/.exec(path)[1])
        const count = page === 1 ? 100 : 3
        if (path.includes('/actions/runs')) {
          return {
            total_count: 103,
            workflow_runs: Array.from({ length: count }, (_, index) =>
              workflowRun(`Workflow ${page}-${index}`, 'success')
            )
          }
        }
        return path.includes('/check-runs')
          ? {
              check_runs: Array.from({ length: count }, (_, index) =>
                checkRun(`Job ${page}-${index}`, 'success')
              )
            }
          : { statuses: [] }
      }
      const sha = 'c'.repeat(40)
      const picture = await createSnapshot({
        request,
        repository: 'example-org/example',
        sha,
        self
      })()
      assert.equal(picture.checkRuns.length, 103)
      assert.equal(picture.workflowRuns.length, 103)
      assert.deepEqual(paths, [
        `/repos/example-org/example/actions/runs?head_sha=${sha}&per_page=100&page=1`,
        `/repos/example-org/example/actions/runs?head_sha=${sha}&per_page=100&page=2`,
        `/repos/example-org/example/commits/${sha}/check-runs?filter=all&per_page=100&page=1`,
        `/repos/example-org/example/commits/${sha}/check-runs?filter=all&per_page=100&page=2`,
        `/repos/example-org/example/commits/${sha}/status?per_page=100&page=1`
      ])
    }
  )

  describe('requests to GitHub', () => {
    // Answers one request after the other from a list, with a clock that
    // only a wait moves on.
    function createApi(answers) {
      let time = 1_000_000
      const waits = []
      const log = []
      const calls = []
      const request = createRequest({
        apiUrl: 'https://api.example.test',
        token: 'not-a-token',
        fetch: async (address, options) => {
          calls.push({ address, options })
          const answer = answers[Math.min(calls.length - 1, answers.length - 1)]
          if (answer instanceof Error) {
            throw answer
          }
          return new Response(JSON.stringify(answer.body ?? {}), {
            status: answer.status,
            headers: answer.headers
          })
        },
        sleep: async (milliseconds) => {
          waits.push(milliseconds)
          time += milliseconds
        },
        now: () => time,
        log: (message) => log.push(message),
        giveUpAt: time + 60 * 60_000
      })
      return { request, waits, log, calls, now: () => time }
    }
    const ok = { status: 200, body: { check_runs: [] } }
    const limited = (headers, status = 403) => ({
      status,
      headers,
      body: { message: 'API rate limit exceeded for installation.' }
    })

    it(
      'waits for the reset of a used-up rate limit and continues',
      { skip: false },
      async () => {
        // The limit resets 20 minutes after the start of this case.
        const reset = String((1_000_000 + 20 * 60_000) / 1000)
        const api = createApi([
          limited({ 'x-ratelimit-remaining': '0', 'x-ratelimit-reset': reset }),
          ok
        ])
        assert.deepEqual(await api.request('/checks'), ok.body)
        assert.equal(api.calls.length, 2)
        assert.deepEqual(api.waits, [20 * 60_000 + 1000])
        assert.match(api.log.join('\n'), /Waiting 1201 second\(s\)/)
        assert.equal(api.calls[0].address, 'https://api.example.test/checks')
        assert.equal(
          api.calls[0].options.headers.authorization,
          'Bearer not-a-token'
        )
      }
    )

    it(
      'waits as long as "retry-after" says, also more than three times',
      { skip: false },
      async () => {
        for (const status of [403, 429]) {
          const answer = limited({ 'retry-after': '30' }, status)
          const api = createApi([answer, answer, answer, answer, ok])
          assert.deepEqual(await api.request('/checks'), ok.body)
          assert.deepEqual(api.waits, [30_000, 30_000, 30_000, 30_000])
        }
        // A secondary rate limit without a header waits one minute.
        const api = createApi([
          {
            status: 403,
            body: { message: 'You have exceeded a secondary rate limit.' }
          },
          { status: 429, body: {} },
          ok
        ])
        assert.deepEqual(await api.request('/checks'), ok.body)
        assert.deepEqual(api.waits, [60_000, 60_000])
      }
    )

    it(
      'keeps the gate running through a rate limit',
      { skip: false },
      async () => {
        const run = workflowRun('Backend', 'success')
        const answers = new Map([
          ['/actions/runs', { workflow_runs: [gateRun, run] }],
          [
            '/check-runs',
            { check_runs: [gateJob(), job(run, 'build', 'success')] }
          ],
          ['/status', { statuses: [] }]
        ])
        let time = 0
        let limitedOnce = false
        const request = createRequest({
          apiUrl: 'https://api.example.test',
          token: 'not-a-token',
          fetch: async (address) => {
            if (address.includes('/check-runs') && !limitedOnce) {
              limitedOnce = true
              return new Response('{"message":"API rate limit exceeded"}', {
                status: 403,
                headers: {
                  'x-ratelimit-remaining': '0',
                  'x-ratelimit-reset': String((time + 600_000) / 1000)
                }
              })
            }
            const [, body] = [...answers].find(([part]) =>
              address.includes(part)
            )
            return new Response(JSON.stringify(body), { status: 200 })
          },
          sleep: async (milliseconds) => {
            time += milliseconds
          },
          now: () => time,
          giveUpAt: 60 * 60_000
        })
        const result = await runGate({
          snapshot: createSnapshot({
            request,
            repository: 'example-org/example',
            sha: 'd'.repeat(40),
            self: own
          }),
          sleep: async (milliseconds) => {
            time += milliseconds
          },
          now: () => time,
          settleMs: 60_000,
          pollMs: 20_000,
          timeoutMs: 60 * 60_000
        })
        assert.equal(result.outcome, 'success')
        assert.deepEqual(result.passed, ['Backend / build (success)'])
        assert.ok(limitedOnce)
        assert.ok(time >= 601_000)
      }
    )

    it(
      'gives up on a rate limit that lasts longer than the gate waits',
      { skip: false },
      async () => {
        const reset = String((1_000_000 + 2 * 60 * 60_000) / 1000)
        const api = createApi([
          limited({ 'x-ratelimit-remaining': '0', 'x-ratelimit-reset': reset })
        ])
        await assert.rejects(
          api.request('/checks'),
          /limits the requests of this repository for 7201 more second\(s\)/
        )
        assert.deepEqual(api.waits, [])
      }
    )

    it(
      'fails at once without the permission, and after three server errors',
      { skip: false },
      async () => {
        // A missing permission is no rate limit, and waiting does not help.
        let api = createApi([
          {
            status: 403,
            headers: { 'x-ratelimit-remaining': '900' },
            body: { message: 'Resource not accessible by integration' }
          }
        ])
        await assert.rejects(
          api.request('/checks'),
          /GitHub answered 403 for \/checks\. Resource not accessible/
        )
        assert.equal(api.calls.length, 1)
        assert.deepEqual(api.waits, [])

        api = createApi([{ status: 404, body: { message: 'Not Found' } }])
        await assert.rejects(api.request('/checks'), /GitHub answered 404/)
        assert.equal(api.calls.length, 1)

        api = createApi([{ status: 502 }])
        await assert.rejects(api.request('/checks'), /GitHub answered 502/)
        assert.equal(api.calls.length, 3)

        // One error of the server or the network does not fail the gate.
        api = createApi([{ status: 502 }, new Error('socket hang up'), ok])
        assert.deepEqual(await api.request('/checks'), ok.body)
        assert.equal(api.calls.length, 3)
      }
    )

    it('reads the wait from the answer of GitHub', { skip: false }, () => {
      const wait = (status, headers, message) =>
        rateLimitWait({
          status,
          headers: new Headers(headers),
          message,
          now: () => 5_000_000
        })
      assert.equal(wait(200, {}), null)
      assert.equal(wait(500, { 'retry-after': '5' }), null)
      assert.equal(wait(403, {}, 'Resource not accessible'), null)
      assert.equal(wait(403, { 'retry-after': '5' }), 5000)
      assert.equal(wait(429, { 'retry-after': '0' }), 1000)
      assert.equal(
        wait(403, {
          'x-ratelimit-remaining': '0',
          'x-ratelimit-reset': '5030'
        }),
        31_000
      )
      // A reset time in the past still waits a moment.
      assert.equal(
        wait(403, { 'x-ratelimit-remaining': '0', 'x-ratelimit-reset': '10' }),
        1000
      )
      assert.equal(wait(429, {}), 60_000)
      assert.equal(wait(403, {}, 'secondary rate limit'), 60_000)
    })
  })

  it('fails when it is started without what it needs', { skip: false }, () => {
    const environment = {
      ...process.env,
      GITHUB_TOKEN: '',
      GITHUB_RUN_ID: '1',
      HEAD_SHA: ''
    }
    let result = run(tmpdir(), process.execPath, [scriptPath], {
      cleanEnv: environment
    })
    assert.equal(result.exitCode, 1, result.output)
    assert.match(
      result.output,
      /These environment variables are missing: GITHUB_TOKEN/
    )

    result = run(tmpdir(), process.execPath, [scriptPath], {
      cleanEnv: {
        ...environment,
        GITHUB_TOKEN: 'not-a-token',
        GITHUB_REPOSITORY: 'example-org/example',
        GATE_CHECK_NAME: self.name,
        HEAD_SHA: 'main'
      }
    })
    assert.equal(result.exitCode, 1, result.output)
    assert.match(result.output, /HEAD_SHA must be a full commit SHA/)
  })
})

describe('all nine packs with the three foundations', () => {
  it(
    'install together, pass the checks, find a file that is not formatted, and uninstall',
    { skip },
    async () => {
      const { repository, runLuna } = createRepository({ withGit: true })
      const foundations = [
        // The README gets its title from the project name.
        ['foundation-repository', ['tier=core', 'projectName=Fixture']],
        ['foundation-documentation', ['tier=core']],
        [
          'foundation-security',
          ['tier=core', 'securityContact=mailto:security@example.com']
        ]
      ]
      for (const [id, parameters] of [...foundations, ...governancePacks]) {
        install(runLuna, id, parameters)
      }
      const installed = snapshot(repository)
      for (const [id] of governancePacks) {
        for (const path of targetsOf(id).keys()) {
          assert.ok(installed.has(path), `${path} of ${id} is missing.`)
        }
      }
      // Both packs that download tools ignore the tool folder.
      const ignore = installed.get('.gitignore')
      assert.match(ignore, /# BEGIN Lunapack downloaded tool ignores/)
      assert.match(ignore, /# BEGIN Lunapack workflow check tool ignores/)

      // Require actual scans of the installed workflows and Dependabot file.
      const workflows = [...installed.keys()].filter((path) =>
        /^\.github\/workflows\/[^/]+\.ya?ml$/.test(path)
      )
      const dependabotPath = '.github/dependabot.yml'
      assert.ok(workflows.length > 0 && installed.has(dependabotPath))
      seedTools(repository)
      let result = pwsh(repository, 'eng/github/workflow-hygiene.ps1')
      assertZizmorClean(result, [...workflows, dependabotPath])
      assert.match(
        result.output,
        new RegExp(
          `actionlint: no finding in ${workflows.length} workflow file`
        )
      )

      // On Windows, npm is a command file that only a shell can start.
      runOrFail(repository, 'npm install --no-audit --no-fund', [], {
        shell: true
      })
      // The install turns on the Git hooks of the repository foundation. Its
      // pre-commit hook would format a staged file, and this test needs a
      // commit with a file that is not formatted. That is the case that the
      // format check is for: a commit that did not go through the hook.
      const hooks = temporaryFolder('no-hooks')
      git(repository, 'config', 'core.hooksPath', hooks)
      // The checks of the documentation foundation accept the installed files.
      result = pwsh(repository, 'lint.ps1')
      assert.equal(result.exitCode, 0, result.output)

      // The titles of the update pull requests pass the commit rules that
      // repository-commitlint installed with the repository foundation.
      // The command checks one message for each start. For the many titles
      // below, the test calls the same rules without a new process.
      const commitlint = (message) =>
        run(repository, 'npx --no-install commitlint', [], {
          shell: true,
          input: `${message}\n`
        })
      const packages = createRequire(join(repository, 'package.json'))
      const fromRepository = async (name) =>
        (await import(pathToFileURL(packages.resolve(name)))).default
      const loadRules = await fromRepository('@commitlint/load')
      const lintMessage = await fromRepository('@commitlint/lint')
      const rules = await loadRules({}, { cwd: repository })
      assert.deepEqual(rules.rules['scope-enum'][2].scopes, [null])
      const accepted = async (titles) => {
        const passing = []
        for (const title of titles) {
          const outcome = await lintMessage(title, rules.rules, {
            parserOpts: rules.parserPreset?.parserOpts,
            plugins: rules.plugins,
            ignores: rules.ignores,
            defaultIgnores: rules.defaultIgnores
          })
          if (outcome.valid) {
            passing.push(title)
          }
        }
        return passing
      }
      result = commitlint(
        'build: Dependencies: bump example from 1.2.3 to 1.2.4'
      )
      assert.equal(result.exitCode, 0, result.output)
      result = commitlint('build(deps): bump example from 1.2.3 to 1.2.4')
      assert.equal(result.exitCode, 1, result.output)
      assert.match(result.output, /scope-enum/)
      assert.match(result.output, /subject-case/)
      const dependabot = parseYaml(
        read(repository, '.github/dependabot.yml'),
        'dependabot.yml'
      )
      const prefixes = dependabot.updates.map(
        (update) => update['commit-message'].prefix
      )
      assert.deepEqual(prefixes, ['ci: Dependencies:'])
      for (const prefix of [...prefixes, 'build: Dependencies:']) {
        const titles = dependabotTitles(prefix)
        assert.equal(titles.length, 18)
        assert.match(titles[0], /^\w+: Dependencies: bump example from 1/)
        assert.deepEqual(await accepted(titles), titles, prefix)
      }
      // A commit as Dependabot writes it, with its text below the title.
      result = commitlint(
        [
          'build: Dependencies: bump example from 1.2.3 to 1.2.4',
          '',
          'Bumps [example](https://github.com/example-org/example) from 1.2.3 to 1.2.4.',
          '- [Release notes](https://github.com/example-org/example/releases)',
          '- [Changelog](https://github.com/example-org/example/blob/main/CHANGELOG.md)',
          '- [Commits](https://github.com/example-org/example/compare/v1.2.3...v1.2.4)',
          '',
          '---',
          'updated-dependencies:',
          '- dependency-name: example',
          '  dependency-version: 1.2.4',
          '  dependency-type: direct:production',
          '  update-type: version-update:semver-patch',
          '...',
          '',
          'Signed-off-by: dependabot[bot] <support@github.com>'
        ].join('\n')
      )
      assert.equal(result.exitCode, 0, result.output)
      // The check must be able to fail: a plain type gives a title whose
      // text starts in lower case in a repository without a commit history,
      // and the scope that Dependabot can add is not in the list.
      assert.deepEqual(
        await accepted(dependabotTitles('build')),
        dependabotTitles('build').filter((title) => /: [A-Z]/.test(title))
      )
      assert.deepEqual(await accepted(dependabotTitles('build(deps)')), [])

      const renovate = JSON.parse(read(repository, 'renovate.json'))
      const titles = renovateTitles(renovate)
      assert.equal(titles.length, 22)
      assert.equal(titles[0], 'build: Update dependency example to v1.2.4')
      assert.equal(titles.at(-1), 'build: Lock file maintenance')
      assert.deepEqual(await accepted(titles), titles)
      // Without the four settings and the rule, no title passes.
      const {
        semanticCommitType,
        semanticCommitScope,
        commitMessageLowerCase,
        ...defaults
      } = renovate
      defaults.packageRules = renovate.packageRules.slice(1)
      assert.equal(
        renovateTitles(defaults)[0],
        'fix(deps): update dependency example to v1.2.4'
      )
      assert.deepEqual(await accepted(renovateTitles(defaults)), [])
      // Each of them is needed.
      for (const [name, change] of [
        ['type', { semanticCommitType: 'chore' }],
        ['scope', { semanticCommitScope: 'deps' }],
        ['lower case', { commitMessageLowerCase: 'auto' }],
        ['rule', { packageRules: renovate.packageRules.slice(1) }]
      ]) {
        const changed = renovateTitles({ ...renovate, ...change })
        assert.ok((await accepted(changed)).length < changed.length, name)
      }

      // The format check needs a working folder without changes.
      const check = 'eng/github/format-check.ps1'
      result = pwsh(repository, check)
      assert.equal(result.exitCode, 2, result.output)
      assert.match(result.output, /the working folder has uncommitted changes/)

      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'feat: Add the packs')
      const base = git(repository, 'rev-parse', 'HEAD')
      result = pwsh(repository, check)
      assert.equal(result.exitCode, 0, result.output)
      assert.match(result.output, /the format task changed no file/)
      assert.equal(git(repository, 'status', '--porcelain'), '')

      // A file that Prettier formats in another way.
      const unformatted = '# Title\n\n\n\n*   one\n*   two\n'
      write(repository, 'docs/unformatted.md', unformatted)
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'docs: Add a page')
      for (const args of [[], ['-Scope', 'changed', '-Base', base]]) {
        result = pwsh(repository, check, args)
        assert.equal(result.exitCode, 1, result.output)
        assert.match(
          result.output,
          /the format task changed 1 file\(s\):\r?\n\s+docs\/unformatted\.md/
        )
        assert.match(
          result.output,
          /run \.\/format\.ps1 on your computer and commit the result/
        )
        assert.notEqual(read(repository, 'docs/unformatted.md'), unformatted)
        // The check commits nothing.
        assert.equal(git(repository, 'rev-parse', 'HEAD~1'), base)
        git(repository, 'checkout', '--', '.')
      }

      // With the formatted file committed, both scopes pass.
      runOrFail(repository, 'pwsh', [
        '-NoLogo',
        '-NoProfile',
        '-File',
        join(repository, 'format.ps1')
      ])
      git(
        repository,
        'commit',
        '--quiet',
        '--all',
        '--message',
        'docs: Format the page'
      )
      for (const args of [[], ['-Scope', 'changed', '-Base', base]]) {
        result = pwsh(repository, check, args)
        assert.equal(result.exitCode, 0, result.output)
      }

      // A base that does not exist is not a formatting problem.
      result = pwsh(repository, check, [
        '-Scope',
        'changed',
        '-Base',
        'origin/missing'
      ])
      assert.equal(result.exitCode, 2, result.output)
      assert.match(result.output, /the check could not run/)

      rmSync(join(repository, 'docs/unformatted.md'))
      for (const [id] of [...governancePacks].reverse()) {
        uninstall(runLuna, id)
      }
      const remaining = snapshot(repository)
      for (const [id] of governancePacks) {
        for (const [path, strategy] of targetsOf(id)) {
          if (strategy === 'merge:section') {
            assert.doesNotMatch(
              remaining.get(path) ?? '',
              /Lunapack (code owners|workflow check)/
            )
          } else if (!targetsOf('foundation-repository').has(path)) {
            assert.ok(!remaining.has(path), `${path} of ${id} is left.`)
          }
        }
      }
      // The section of the other pack that downloads tools stays.
      assert.match(
        remaining.get('.gitignore'),
        /# BEGIN Lunapack downloaded tool ignores/
      )
      assert.ok(remaining.has('format.ps1'))
    }
  )
})
