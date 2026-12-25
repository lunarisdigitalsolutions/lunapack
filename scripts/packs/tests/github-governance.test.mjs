// Installs the GitHub governance packs and runs what they install:
//
// - Each pack installs into an empty repository and into one that already has
//   its files, installs a second time without a change, and uninstalls.
// - All nine install together with the three foundations. The result passes
//   the workflow check and the checks of the documentation foundation.
// - The generated Dependabot, Renovate, ruleset, and label files are valid.
// - Every workflow in the catalog passes actionlint and the pin check, and the
//   pin check fails on an action that is not pinned.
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
  chmodSync,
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
import { tmpdir } from 'node:os'
import { delimiter, dirname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'
import { fileURLToPath, pathToFileURL } from 'node:url'

import { loadConfig } from '../generate-catalog.mjs'
import { latestReleases, readCatalog, resolveGraph } from '../lib/catalog.mjs'
import { validate } from '../lib/json-schema-subset.mjs'
import { parseYaml } from '../lib/yaml-subset.mjs'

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
    input: '',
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

// Downloads a file once and stops when its checksum differs.
async function pinnedJson(address, checksum) {
  const response = await fetch(address)
  assert.ok(response.ok, `${address} answered ${response.status}.`)
  const content = Buffer.from(await response.arrayBuffer())
  assert.equal(
    createHash('sha256').update(content).digest('hex'),
    checksum,
    `The checksum of ${address} differs.`
  )
  return JSON.parse(content.toString('utf8'))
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
          assert.equal(update['commit-message'].include, 'scope')
          assert.equal(
            update['commit-message'].prefix,
            name === 'github-actions' ? 'ci' : 'build'
          )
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
        [['minor'], ['patch'], ['digest', 'pinDigest']]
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
      { contents: 'read', checks: 'read', statuses: 'read' }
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
    const folder = join(repository, '.github/workflows')
    mkdirSync(folder, { recursive: true })
    const names = []
    for (const release of latestReleases(releases)) {
      const files = release.managedFiles.filter(
        (file) =>
          file.source && /^\.github\/(workflows|actions)\//.test(file.target)
      )
      if (files.length === 0) {
        continue
      }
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
        for (const file of files) {
          copyFileSync(
            join(scratch.repository, file.target),
            join(folder, `${release.id}--${file.target.split('/').at(-1)}`)
          )
          names.push(`${release.id}: ${file.target}`)
        }
        continue
      }
      for (const file of files) {
        copyFileSync(
          join(catalogFolder, release.id, release.version, file.source),
          join(folder, `${release.id}--${file.target.split('/').at(-1)}`)
        )
        names.push(`${release.id}: ${file.target}`)
      }
    }
    install(runLuna, 'github-workflow-hygiene')
    return { repository, names }
  }

  it(
    'finds no error and no unpinned action in any workflow of the catalog',
    { skip },
    () => {
      const { repository, names } = installCatalogWorkflows()
      for (const [id, file] of own) {
        assert.ok(
          names.includes(`${id}: .github/workflows/${file}`),
          names.join('\n')
        )
      }
      assert.ok(names.length >= 12, names.join('\n'))
      seedTools(repository)
      const result = pwsh(repository, 'eng/github/workflow-hygiene.ps1', [
        '-Only',
        'pins,actionlint'
      ])
      assert.equal(result.exitCode, 0, result.output)
      assert.match(
        result.output,
        /pins: every action in \d+ file\(s\) is pinned/
      )
      assert.match(result.output, /actionlint: no finding in \d+ workflow file/)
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
      // An action file below .github/actions is checked as well.
      check(`actions/checkout@${sha}`)
      write(
        repository,
        '.github/actions/sample/action.yml',
        'name: Sample\nruns:\n  using: composite\n  steps:\n    - uses: example-org/example-action@v1\n'
      )
      const result = pwsh(repository, 'eng/github/workflow-hygiene.ps1', [
        '-Only',
        'pins'
      ])
      assert.equal(result.exitCode, 1, result.output)
      assert.match(result.output, /\.github\/actions\/sample\/action\.yml:5:/)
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
  const stubSource = join(testFolder, 'fixtures', 'github', 'gh')
  const repositoryName = 'example-org/example'

  // A folder with the stand-in for gh, first on the PATH.
  function createStub(state) {
    const folder = temporaryFolder('gh')
    copyFileSync(stubSource, join(folder, 'gh'))
    chmodSync(join(folder, 'gh'), 0o755)
    // On Windows, PowerShell starts this script for the command "gh".
    writeFileSync(
      join(folder, 'gh.ps1'),
      "& node (Join-Path $PSScriptRoot 'gh') @args\nexit $LASTEXITCODE\n"
    )
    writeFileSync(
      join(folder, 'state.json'),
      JSON.stringify({
        signedIn: true,
        admin: true,
        canWriteLabels: true,
        repository: repositoryName,
        rulesets: [],
        labels: [],
        ...state
      })
    )
    writeFileSync(join(folder, 'calls.jsonl'), '')
    return {
      env: { PATH: `${folder}${delimiter}${process.env.PATH}` },
      state: () => JSON.parse(readFileSync(join(folder, 'state.json'), 'utf8')),
      calls: () =>
        readFileSync(join(folder, 'calls.jsonl'), 'utf8')
          .split('\n')
          .filter(Boolean)
          .map((line) => JSON.parse(line)),
      reset: () => writeFileSync(join(folder, 'calls.jsonl'), '')
    }
  }

  // The calls that would change something on GitHub.
  const changes = (calls) =>
    calls.filter(
      (args) =>
        (args[0] === 'api' && args[args.indexOf('--method') + 1] !== 'GET') ||
        (args[0] === 'label' && args[1] !== 'list') ||
        !['api', 'label', 'auth', 'repo'].includes(args[0])
    )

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
          [
            {},
            ['-Repository', 'not a repository'],
            /is not a repository in the form owner\/name/
          ],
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
        assert.deepEqual(
          calls.map((args) => `${args[1]} ${args[2]}`),
          [
            ...wanted
              .filter((label) => !['bug', 'enhancement'].includes(label.name))
              .map((label) => `create ${label.name}`),
            'edit enhancement'
          ]
        )
        assert.deepEqual(calls[0].slice(3), [
          '--repo',
          repositoryName,
          '--color',
          '0075ca',
          '--description',
          'A change to the documentation.'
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
        assert.deepEqual(
          changes(stub.calls()).map((args) => args.slice(0, 3)),
          [['label', 'delete', 'wontfix']]
        )
        assert.ok(changes(stub.calls())[0].includes('--yes'))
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
      'ends with exit code 2 and changes nothing when it cannot run',
      { skip },
      () => {
        const repository = createProject('github-labels')
        for (const [state, message] of [
          [{ signedIn: false }, /is not signed in/],
          [
            { canWriteLabels: false },
            /change\(s\) failed\. Changing labels needs the Triage role/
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
            '[{"name":"-a","color":"ffffff","description":""}]',
            /starts with '-'/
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

        const result = pwsh(repository, script, ['-Apply'], withoutGh())
        assert.equal(result.exitCode, 2, result.output)
        assert.match(result.output, /the GitHub CLI was not found/)
      }
    )
  })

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
  const { createSnapshot, evaluate, runGate } = await import(
    pathToFileURL(scriptPath)
  )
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

  it('never waits for itself', { skip: false }, async () => {
    // By name: every run of the gate job, also an earlier one that failed.
    const earlier = checkRun(self.name, 'failure')
    assert.equal(
      evaluate({ checkRuns: [gate(), earlier], self }).state,
      'success'
    )
    // By check run: also when the job has another name than the script knows.
    const renamed = checkRun('Gate', null, { id: 1 })
    assert.equal(evaluate({ checkRuns: [renamed], self }).state, 'success')
    assert.equal(
      evaluate({ checkRuns: [renamed], self: { name: self.name } }).state,
      'pending'
    )
  })

  it('reads every page of checks and statuses', { skip: false }, async () => {
    const paths = []
    const request = async (path) => {
      paths.push(path)
      const page = Number(/[?&]page=(\d+)/.exec(path)[1])
      const count = page === 1 ? 100 : 3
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
    assert.deepEqual(paths, [
      `/repos/example-org/example/commits/${sha}/check-runs?filter=latest&per_page=100&page=1`,
      `/repos/example-org/example/commits/${sha}/check-runs?filter=latest&per_page=100&page=2`,
      `/repos/example-org/example/commits/${sha}/status?per_page=100&page=1`
    ])
  })

  it('fails when it is started without what it needs', { skip: false }, () => {
    const environment = { ...process.env, GITHUB_TOKEN: '', HEAD_SHA: '' }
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
    () => {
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

      // The workflows of all installed packs, and the Dependabot file.
      seedTools(repository)
      let result = pwsh(repository, 'eng/github/workflow-hygiene.ps1')
      assert.equal(result.exitCode, 0, result.output)
      assert.match(result.output, /actionlint: no finding in 3 workflow file/)
      assert.match(result.output, /zizmor: no finding in 4 file/)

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
