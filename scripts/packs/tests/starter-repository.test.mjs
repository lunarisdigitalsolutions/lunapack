// The acceptance test of the starter-repository composite. One install into an
// empty Git repository must give a repository that works: the Node packages
// install, the root tasks pass, the format task changes nothing, a commit goes
// through the Git hooks, Git tracks every installed file, and every step that
// an installed workflow runs passes for a first pull request.
//
// It runs for the default tier and for the highest tier. The first case uses
// Dependabot and no code owner, and the second one Renovate and a code owner,
// so both update tools and both states of the code owner rules are covered.
// The scripts for the ruleset and the labels run as a dry run against a
// stand-in for the GitHub CLI. Nothing reaches GitHub.
//
// Two more tests pin what the page of the pack says: when the starter
// installs code owners, and what the licence check reports at the core tier.
//
// The fixture tests in composites.test.mjs install the starter into a
// repository that already has files, and uninstall it.
//
// The test downloads packages from the npm registry and the pinned releases
// of Gitleaks, actionlint, and zizmor, each once. Set LUNA_CLI to the Luna
// executable. The tasks need PowerShell 7 (pwsh). Without either, the tests
// are skipped locally and fail in CI.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  appendFileSync,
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
import { dirname, extname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

import { loadConfig } from '../generate-catalog.mjs'
import { parseYaml } from '../lib/yaml-subset.mjs'
import { changingCalls, createGhStub } from './support/github-stub.mjs'

const starter = 'starter-repository'
const projectName = 'Fixture project'
const catalogFolder = loadConfig().catalogFolder
const catalogCopy = '.catalog'
const luna = process.env.LUNA_CLI ? resolve(process.env.LUNA_CLI) : null
const hasPwsh =
  spawnSync('pwsh', ['-NoLogo', '-NoProfile', '-Command', 'exit 0'], {
    encoding: 'utf8'
  }).status === 0
const skip = !luna
  ? 'LUNA_CLI is not set'
  : !hasPwsh
    ? 'pwsh is not installed'
    : false
const minutes = 60_000
const packPage = resolve(
  dirname(fileURLToPath(import.meta.url)),
  '../../../docs/developer/packs/reference/packs/starter-repository.md'
)
const defaultOwner = '@example-org/maintainers'
const securityContact = 'mailto:security@example.com'

// Steps of installed workflows that cannot run outside GitHub, each with the
// reason. Every other step with a command runs in this test.
const notLocal = new Map([
  [
    'node .github/scripts/required-check.mjs',
    'It asks GitHub for the checks of a commit. The governance test runs it against a stand-in.'
  ]
])

// The values that GitHub gives a workflow of a pull request against main.
const workflowContext = new Map([['github.base_ref', 'main']])

// The packages that the licence check of security-license-check@1.0.0 reports
// right after an install at the core tier. They belong to the tools of the
// documentation foundation. The starter leaves the licence workflow out for
// this reason, and the page of the pack names the same three.
const licenceFindings = [
  ['@cspell/dict-django', 'WTFPL'],
  ['@cspell/dict-en-common-misspellings', 'CC-BY-SA-4.0'],
  ['spdx-exceptions', 'CC-BY-3.0']
]

// What Git may ignore after the install: the folders of the package manager,
// of Husky, and of the downloaded tools.
const toolCaches = ['.husky/_/', '.tools/', 'node_modules/']

const cases = [
  {
    name: 'the default tier with Dependabot',
    parameters: [`projectName=${projectName}`],
    workflows: [
      'dependency-scan.yml',
      'format-check.yml',
      'required-check.yml',
      'secret-scan.yml',
      'workflow-hygiene.yml'
    ],
    // zizmor also reads the Dependabot file.
    zizmorFiles: 6,
    codeOwnerReview: false,
    has: ['.github/dependabot.yml', '.mcp.json', 'CLAUDE.md'],
    hasNot: [
      'renovate.json',
      'SECURITY.md',
      '.github/CODEOWNERS',
      'eng/security/license-check.ps1',
      // Their workflows have findings of zizmor, so the starter leaves the
      // packs out.
      '.github/workflows/pull-request-validation.yml',
      '.github/workflows/pull-request-check-gate.yml'
    ],
    updateTitles: [
      'ci: Dependencies: bump the github-actions-minor group with 2 updates',
      'build: Dependencies: bump example from 1.2.3 to 1.2.4'
    ]
  },
  {
    name: 'the advanced tier with Renovate and a code owner',
    parameters: [
      `projectName=${projectName}`,
      'tier=advanced',
      'updater=renovate',
      `securityContact=${securityContact}`,
      `defaultOwner=${defaultOwner}`
    ],
    workflows: [
      'dependency-scan.yml',
      'format-check.yml',
      'required-check.yml',
      'secret-scan.yml',
      'workflow-hygiene.yml'
    ],
    // No Dependabot file, and zizmor does not read renovate.json.
    zizmorFiles: 5,
    codeOwnerReview: true,
    has: [
      'renovate.json',
      'SECURITY.md',
      '.github/CODEOWNERS',
      '.git-blame-ignore-revs',
      'docs/architecture/01-introduction-and-goals.md',
      'eng/tasks/lint.d/60-link-check.ps1',
      'eng/security/license-check.ps1'
    ],
    // The licence check reports packages of the installed tools, so the
    // starter installs its script and leaves its workflow out.
    hasNot: ['.github/dependabot.yml', '.github/workflows/license-check.yml'],
    updateTitles: [
      'build: Update dependency example to v1.2.4',
      'build: Lock file maintenance'
    ]
  }
]

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true, maxRetries: 5 })
  }
})

function temporaryFolder(name) {
  const folder = mkdtempSync(join(tmpdir(), `luna-starter-${name}-`))
  temporaryFolders.push(folder)
  return folder
}

function run(folder, command, args, options = {}) {
  const environment = { ...process.env, NO_COLOR: '1', ...options.env }
  // The link check must stay offline, whatever the caller has set.
  delete environment.LINK_CHECK_EXTERNAL
  const result = spawnSync(command, args, {
    cwd: folder,
    encoding: 'utf8',
    env: environment,
    input: options.input ?? '',
    shell: options.shell ?? false,
    timeout: 8 * minutes
  })
  if (result.error) {
    throw result.error
  }
  return {
    exitCode: result.status,
    // Some tools color their report whatever the environment says.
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

const pwsh = (repository, script, args = [], options = {}) =>
  run(
    repository,
    'pwsh',
    ['-NoLogo', '-NoProfile', '-File', join(repository, script), ...args],
    options
  )

const read = (repository, path) => readFileSync(join(repository, path), 'utf8')

// A new, empty Git repository with a Luna project and the catalog as its
// source.
function createRepository() {
  const root = temporaryFolder('repository')
  const repository = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(repository)
  mkdirSync(profile)
  git(repository, 'init', '--quiet', '--initial-branch', 'main')
  git(repository, 'config', 'user.name', 'Fixture')
  git(repository, 'config', 'user.email', 'fixture@example.com')
  git(repository, 'config', 'commit.gpgsign', 'false')
  // The installed .gitattributes sets the line endings. Git must not change
  // them on its own, or the format check would see files that differ.
  git(repository, 'config', 'core.autocrlf', 'false')
  // A local source must be inside the project. It is not part of the
  // repository under test, so Git does not see it.
  cpSync(catalogFolder, join(repository, catalogCopy), { recursive: true })
  appendFileSync(
    join(repository, '.git', 'info', 'exclude'),
    `${catalogCopy}/\n`
  )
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

// Every file below the folder, with forward slashes, without what Git, the
// package manager, and the tools keep, and without the catalog copy.
function listFiles(repository, folder = '') {
  const left = new Set(['.git', 'node_modules', '.tools', catalogCopy])
  const files = []
  for (const entry of readdirSync(join(repository, folder), {
    withFileTypes: true
  })) {
    const path = folder ? `${folder}/${entry.name}` : entry.name
    if (left.has(path) || path === '.husky/_') {
      continue
    }
    if (entry.isDirectory()) {
      files.push(...listFiles(repository, path))
    } else {
      files.push(path)
    }
  }
  return files.sort()
}

// Gitleaks, actionlint, and zizmor are downloaded once, by the scripts of the
// packs in the first case, and then copied into the next repository.
let toolFolder = null
function seedTools(repository) {
  if (toolFolder) {
    cpSync(toolFolder, join(repository, '.tools'), { recursive: true })
  }
}
function keepTools(repository) {
  if (!toolFolder && existsSync(join(repository, '.tools'))) {
    toolFolder = join(temporaryFolder('tools'), '.tools')
    cpSync(join(repository, '.tools'), toolFolder, { recursive: true })
  }
}

// The names of the jobs of a workflow file.
function jobNames(repository, file) {
  const workflow = parseYaml(read(repository, file), file)
  return Object.values(workflow.jobs).map((job) => job.name)
}

const installStarter = (runLuna, parameters) =>
  runLuna(
    'install',
    `${starter}@1.0.0`,
    '--scripts',
    'skip',
    ...parameters.flatMap((value) => ['--parameter', value])
  )

// The pull request rule of the installed ruleset file.
function pullRequestRule(repository) {
  const ruleset = JSON.parse(
    read(repository, '.github/rulesets/default-branch.json')
  )
  return ruleset.rules.find((rule) => rule.type === 'pull_request').parameters
}

// Every step with a command, of every installed workflow. The list comes from
// the files, so a workflow that a later version of the starter adds is run
// here without a change to this test.
function workflowSteps(repository) {
  const steps = []
  const folder = '.github/workflows'
  for (const file of readdirSync(join(repository, folder)).sort()) {
    const workflow = parseYaml(
      read(repository, `${folder}/${file}`),
      `${folder}/${file}`
    )
    const commands = Object.values(workflow.jobs)
      .flatMap((job) => job.steps ?? [])
      .filter((step) => step.run !== undefined)
    assert.ok(commands.length > 0, `${file} has no step with a command.`)
    steps.push(...commands.map((step) => ({ ...step, file })))
  }
  return steps
}

// Says whether GitHub would run the step. The installed workflows only use
// conditions on the existence of files.
function stepApplies(repository, step) {
  if (step.if === undefined) {
    return true
  }
  const match = String(step.if).match(
    /^\$\{\{\s*hashFiles\(([^)]*)\)\s*!=\s*''\s*\}\}$/
  )
  assert.ok(
    match,
    `${step.file}: this test cannot read the condition "${step.if}" of the step "${step.name}".`
  )
  return [...match[1].matchAll(/'([^']+)'/g)].some(([, path]) =>
    existsSync(join(repository, path))
  )
}

function stepEnvironment(step) {
  const environment = {}
  for (const [name, value] of Object.entries(step.env ?? {})) {
    const match = String(value).match(/^\$\{\{\s*([\w.]+)\s*\}\}$/)
    if (match) {
      assert.ok(
        workflowContext.has(match[1]),
        `${step.file}: this test has no value for "${match[1]}" of the step "${step.name}".`
      )
      environment[name] = workflowContext.get(match[1])
    } else {
      assert.doesNotMatch(String(value), /\$\{\{/, `${step.file}: ${name}`)
      environment[name] = String(value)
    }
  }
  return environment
}

// Runs the steps of the installed workflows as GitHub does for a pull
// request against main, and expects each to pass. Returns the output of each
// command.
function runWorkflowSteps(repository) {
  const outputs = new Map()
  for (const step of workflowSteps(repository)) {
    const command = String(step.run).trim()
    if (notLocal.has(command) || !stepApplies(repository, step)) {
      continue
    }
    const options = { env: stepEnvironment(step) }
    const result =
      step.shell === 'pwsh'
        ? // GitHub stops the script on the first error and passes the exit
          // code of the last command on.
          run(
            repository,
            'pwsh',
            [
              '-NoLogo',
              '-NoProfile',
              '-Command',
              `$ErrorActionPreference = 'Stop'\n${command}\nif (Test-Path -LiteralPath variable:LASTEXITCODE) { exit $LASTEXITCODE }`
            ],
            options
          )
        : run(repository, command, [], { ...options, shell: true })
    assert.equal(
      result.exitCode,
      0,
      `${step.file}: the step "${step.name}" ("${command}") failed:\n${result.output}`
    )
    outputs.set(command, result.output)
  }
  return outputs
}

// The packages that the licence check does not allow, by name.
function licenceCheck(repository) {
  const result = pwsh(repository, 'eng/security/license-check.ps1')
  const reported = [
    ...result.output.matchAll(
      /^\s*not allowed: (\S+) \S+ \(npm, package-lock\.json\) has the licence '([^']+)'\.$/gm
    )
  ].map(([, name, licence]) => [name, licence])
  return { ...result, reported }
}

// The exception entries that the page of the pack tells the reader to add.
function documentedExceptions() {
  const page = readFileSync(packPage, 'utf8')
  const block = [...page.matchAll(/```json\r?\n([\s\S]*?)```/g)]
    .map(([, json]) => JSON.parse(json))
    .find((value) => Array.isArray(value.exceptions))
  assert.ok(block, 'The page of the pack has no JSON block with "exceptions".')
  return block.exceptions
}

describe('requirements', () => {
  it('has the Luna CLI and PowerShell 7 in CI', () => {
    assert.ok(luna || !process.env.CI, 'Set LUNA_CLI to the Luna executable.')
    assert.ok(hasPwsh || !process.env.CI, 'pwsh is not installed.')
  })
})

describe(`${starter} in an empty Git repository`, () => {
  for (const scenario of cases) {
    it(
      `gives a working repository with one install (${scenario.name})`,
      { skip, timeout: 25 * minutes },
      () => {
        const { repository, runLuna } = createRepository()

        // One install. Scripts are skipped as in the other pack tests: the
        // one script of the graph runs "npm install" for Commitlint, and the
        // package install below does the same from package.json.
        let result = installStarter(runLuna, scenario.parameters)
        assert.equal(result.exitCode, 0, result.output)
        // The instruction of the starter names the steps that the install
        // does not do.
        assert.match(result.output, /After the first push/)
        assert.match(result.output, /apply-ruleset\.ps1 -Apply/)
        assert.match(result.output, /sync-labels\.ps1 -Apply/)
        // It is the one list for the parts that the starter references. Their
        // own instructions would repeat it, and the one of the security
        // foundation would recommend workflow packs that are installed.
        for (const part of [
          'foundation-repository',
          'foundation-documentation',
          'foundation-security',
          'github-ruleset',
          'github-labels'
        ]) {
          assert.doesNotMatch(
            result.output,
            new RegExp(`Pack '${part}' includes setup instructions`)
          )
        }
        // The tools must not check the copy of the catalog, and Luna does not
        // need it after the install.
        rmSync(join(repository, catalogCopy), { recursive: true, force: true })

        const installed = listFiles(repository)
        for (const path of scenario.has) {
          assert.ok(installed.includes(path), `${path} is missing.`)
        }
        for (const path of scenario.hasNot) {
          assert.ok(!installed.includes(path), `${path} was installed.`)
        }
        assert.deepEqual(
          readdirSync(join(repository, '.github/workflows')).sort(),
          scenario.workflows
        )

        // Every installed JSON and YAML file can be read.
        for (const path of installed) {
          if (extname(path) === '.json') {
            assert.doesNotThrow(
              () => JSON.parse(read(repository, path)),
              `${path} is not valid JSON.`
            )
          }
          if (['.yml', '.yaml'].includes(extname(path))) {
            assert.doesNotThrow(
              () => parseYaml(read(repository, path), path),
              `${path} is not valid YAML.`
            )
          }
        }
        // The server list starts empty: the install brings no tool server.
        assert.deepEqual(JSON.parse(read(repository, '.mcp.json')), {
          mcpServers: {}
        })

        // README.md and AGENTS.md start with the project name as their one
        // title, and the README sections come in the order of the packs.
        for (const path of ['README.md', 'AGENTS.md']) {
          const titles = read(repository, path).match(/^# .*$/gm)
          assert.deepEqual(titles, [`# ${projectName}`], path)
        }
        assert.deepEqual(read(repository, 'README.md').match(/^## .*$/gm), [
          '## Purpose',
          '## Build',
          '## Run',
          '## Test',
          '## Tasks',
          '## Documentation',
          '## Security checks'
        ])
        assert.match(read(repository, 'AGENTS.md'), /`\.\/lint\.ps1`/)

        // The one required status check of the ruleset is the job of the
        // installed gate workflow.
        const ruleset = JSON.parse(
          read(repository, '.github/rulesets/default-branch.json')
        )
        const required = ruleset.rules
          .find((rule) => rule.type === 'required_status_checks')
          .parameters.required_status_checks.map((check) => check.context)
        assert.deepEqual(
          required,
          jobNames(repository, '.github/workflows/required-check.yml')
        )
        // A review by a code owner is required exactly when the starter
        // installed the CODEOWNERS file.
        assert.equal(
          pullRequestRule(repository).require_code_owner_review,
          scenario.codeOwnerReview
        )
        assert.equal(
          installed.includes('.github/CODEOWNERS'),
          scenario.codeOwnerReview
        )

        // The settings scripts run as a dry run against the stand-in for the
        // GitHub CLI. They report the difference and change nothing.
        const stub = createGhStub(temporaryFolder('gh'))
        result = pwsh(repository, 'eng/github/apply-ruleset.ps1', [], {
          env: stub.env
        })
        assert.equal(result.exitCode, 1, result.output)
        assert.match(
          result.output,
          /this was a dry run, and nothing was changed/
        )
        // The script warns when no workflow has a job with the required name.
        assert.doesNotMatch(result.output, /warning/)
        result = pwsh(repository, 'eng/github/sync-labels.ps1', [], {
          env: stub.env
        })
        assert.equal(result.exitCode, 1, result.output)
        assert.match(result.output, /10 to create, 0 to update, 0 to delete/)
        assert.match(
          result.output,
          /this was a dry run, and nothing was changed/
        )
        assert.ok(stub.calls().length > 0)
        assert.deepEqual(changingCalls(stub.calls()), [])
        assert.deepEqual(stub.state().rulesets, [])
        assert.deepEqual(stub.state().labels, [])

        // The package install works and turns on the Git hooks.
        // On Windows, npm is a command file that only a shell can start.
        runOrFail(repository, 'npm install --no-audit --no-fund', [], {
          shell: true
        })
        assert.ok(existsSync(join(repository, '.husky/_')))

        // Git tracks every installed file. Only the folders of the tools are
        // ignored.
        git(repository, 'add', '--all')
        const ignored = git(repository, 'status', '--porcelain', '--ignored')
          .split(/\r?\n/)
          .filter((line) => line.startsWith('!! '))
          .map((line) => line.slice(3))
        for (const path of ignored) {
          assert.ok(toolCaches.includes(path), `Git ignores ${path}.`)
        }
        const tracked = new Set(git(repository, 'ls-files').split(/\r?\n/))
        for (const path of installed) {
          assert.ok(tracked.has(path), `Git does not track ${path}.`)
        }

        // The four root tasks pass right after the install, and the format
        // task changes no file.
        for (const task of ['init', 'format', 'lint', 'test']) {
          result = pwsh(repository, `${task}.ps1`)
          assert.equal(result.exitCode, 0, `${task}.ps1:\n${result.output}`)
        }
        assert.match(result.output, /test: nothing to do/)
        assert.equal(
          git(repository, 'diff', '--name-only'),
          '',
          'The format task changed a file right after the install.'
        )

        // A commit goes through the hooks: the secret scan, lint-staged, and
        // Commitlint. A message that is not conventional is rejected.
        seedTools(repository)
        result = run(repository, 'git', ['commit', '-m', 'added stuff'])
        assert.notEqual(result.exitCode, 0, result.output)
        assert.match(result.output, /type may not be empty/)
        result = run(repository, 'git', [
          'commit',
          '-m',
          'build: Add the repository starter'
        ])
        assert.equal(result.exitCode, 0, result.output)
        assert.ok(existsSync(join(repository, '.tools/gitleaks')))
        assert.equal(git(repository, 'status', '--porcelain'), '')
        assert.match(
          git(repository, 'log', '--format=%s'),
          /^build: Add the repository starter$/
        )

        // The titles that the update tool gives its pull requests pass the
        // installed commit rules.
        for (const title of scenario.updateTitles) {
          result = run(repository, 'npx --no-install commitlint', [], {
            shell: true,
            input: `${title}\n`
          })
          assert.equal(result.exitCode, 0, `${title}:\n${result.output}`)
        }

        // The format check passes on the commit, over every file.
        result = pwsh(repository, 'eng/github/format-check.ps1')
        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /the format task changed no file/)

        // The first pull request: the commit above is the default branch,
        // and a branch adds one change. The lock file is part of the commit,
        // because "npm ci" and the dependency scan read it.
        assert.ok(tracked.has('package-lock.json'))
        git(repository, 'update-ref', 'refs/remotes/origin/main', 'HEAD')
        git(repository, 'switch', '--quiet', '--create', 'first-change')
        appendFileSync(
          join(repository, 'README.md'),
          '\nThe first change of the project.\n'
        )
        git(repository, 'add', '--all')
        runOrFail(repository, 'git', [
          'commit',
          '-m',
          'docs: Describe the first change'
        ])

        // Every step that an installed workflow runs passes for this pull
        // request: the package install from the lock file, the format check
        // of the changed files, the secret scan of the history, the
        // dependency scan, and the workflow check.
        const outputs = runWorkflowSteps(repository)
        for (const script of [
          './eng/security/dependency-scan.ps1',
          './eng/security/secret-scan.ps1',
          './eng/github/workflow-hygiene.ps1'
        ]) {
          assert.ok(outputs.has(script), `No workflow ran ${script}.`)
        }
        assert.ok(
          [...outputs.keys()].some((command) =>
            command.startsWith('./eng/github/format-check.ps1 -Scope changed')
          )
        )
        assert.ok(existsSync(join(repository, '.husky/_')))

        // The workflow check read every installed workflow.
        result = { output: outputs.get('./eng/github/workflow-hygiene.ps1') }
        const count = scenario.workflows.length
        assert.match(
          result.output,
          new RegExp(`pins: every action in ${count} file\\(s\\) is pinned`)
        )
        assert.match(
          result.output,
          new RegExp(`actionlint: no finding in ${count} workflow file`)
        )
        assert.match(
          result.output,
          new RegExp(`zizmor: no finding in ${scenario.zizmorFiles} file`)
        )

        // The tools left nothing behind that Git would see.
        assert.equal(git(repository, 'status', '--porcelain'), '')
        keepTools(repository)
      }
    )
  }
})

describe(`${starter} and code owners`, () => {
  const tiers = [
    ['foundational', []],
    ['core', [`securityContact=${securityContact}`]],
    ['advanced', [`securityContact=${securityContact}`]]
  ]
  for (const [tier, more] of tiers) {
    it(
      `installs code owners with defaultOwner only (${tier})`,
      { skip, timeout: 5 * minutes },
      () => {
        const parameters = [
          `projectName=${projectName}`,
          `tier=${tier}`,
          ...more
        ]

        // Without the parameter the install asks for nothing more, writes no
        // CODEOWNERS file, and requires no review by a code owner.
        let { repository, runLuna } = createRepository()
        let result = installStarter(runLuna, parameters)
        assert.equal(result.exitCode, 0, result.output)
        assert.ok(!existsSync(join(repository, '.github/CODEOWNERS')))
        assert.equal(
          pullRequestRule(repository).require_code_owner_review,
          false
        )
        assert.doesNotMatch(result.output, /CODEOWNERS/)

        // With it, at every tier, the file names the owner and the ruleset
        // requires the review.
        ;({ repository, runLuna } = createRepository())
        result = installStarter(runLuna, [
          ...parameters,
          `defaultOwner=${defaultOwner}`
        ])
        assert.equal(result.exitCode, 0, result.output)
        assert.match(
          read(repository, '.github/CODEOWNERS'),
          new RegExp(`^\\* ${defaultOwner}$`, 'm')
        )
        assert.equal(
          pullRequestRule(repository).require_code_owner_review,
          true
        )
        assert.match(result.output, /\.github\/CODEOWNERS/)
      }
    )
  }

  it(
    'does not take the review setting of the ruleset as a parameter',
    { skip, timeout: 5 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      const result = installStarter(runLuna, [
        `projectName=${projectName}`,
        'requireCodeOwnerReview=true'
      ])
      assert.notEqual(result.exitCode, 0, result.output)
      assert.match(
        result.output,
        /Parameter 'requireCodeOwnerReview' is fixed by a composite pack\./
      )
      assert.ok(!existsSync(join(repository, 'README.md')))
    }
  )
})

// The starter leaves github-license-check-workflow out, because the licence
// check does not pass right after the install. This test pins that state and
// the steps of the page that turn the workflow on. When it fails because the
// check passes, or reports other packages, correct the page of the pack and
// decide again whether the starter can include the workflow.
describe(`${starter} and the licence check`, () => {
  it(
    'reports three packages of the installed tools at the core tier, until the documented exceptions are added',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      let result = installStarter(runLuna, [
        `projectName=${projectName}`,
        'tier=core',
        `securityContact=${securityContact}`
      ])
      assert.equal(result.exitCode, 0, result.output)
      assert.ok(
        !existsSync(join(repository, '.github/workflows/license-check.yml'))
      )
      runOrFail(repository, 'npm install --no-audit --no-fund', [], {
        shell: true
      })

      // The known state: the script of the core tier ends with 1 and names
      // exactly these packages.
      result = licenceCheck(repository)
      assert.equal(result.exitCode, 1, result.output)
      assert.deepEqual(result.reported, licenceFindings, result.output)

      // The page names the same packages, and its entries make the check
      // pass.
      const exceptions = documentedExceptions()
      assert.deepEqual(
        exceptions.map((entry) => entry.package),
        licenceFindings.map(([name]) => name)
      )
      const policyPath = join(repository, 'eng/security/license-policy.json')
      const policy = JSON.parse(readFileSync(policyPath, 'utf8'))
      assert.deepEqual(policy.exceptions, [])
      policy.exceptions = exceptions
      writeFileSync(policyPath, `${JSON.stringify(policy, null, 2)}\n`)
      result = licenceCheck(repository)
      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(result.reported, [])

      // The state before the change is the default branch.
      seedTools(repository)
      git(repository, 'add', '--all')
      runOrFail(repository, 'git', [
        'commit',
        '-m',
        'build: Add the repository starter'
      ])
      git(repository, 'update-ref', 'refs/remotes/origin/main', 'HEAD')
      git(repository, 'switch', '--quiet', '--create', 'licence-check')

      // Then the workflow pack installs on its own, and a pull request with
      // the policy and the workflow passes every step of every workflow.
      result = runLuna(
        'install',
        'github-license-check-workflow@1.0.0',
        '--scripts',
        'skip'
      )
      assert.equal(result.exitCode, 0, result.output)
      rmSync(join(repository, catalogCopy), { recursive: true, force: true })
      git(repository, 'add', '--all')
      runOrFail(repository, 'git', [
        'commit',
        '-m',
        'ci: Turn on the licence check'
      ])
      const outputs = runWorkflowSteps(repository)
      assert.ok(outputs.has('./eng/security/license-check.ps1'))
      assert.match(
        outputs.get('./eng/github/workflow-hygiene.ps1'),
        /actionlint: no finding in 6 workflow file/
      )
      assert.equal(git(repository, 'status', '--porcelain'), '')
      keepTools(repository)
    }
  )
})
