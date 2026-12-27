// The acceptance test of the starter-repository composite. One install into an
// empty Git repository must give a repository that works: the Node packages
// install, the root tasks pass, the format task changes nothing, a commit goes
// through the Git hooks, the workflow check passes over every installed
// workflow, and Git tracks every installed file.
//
// It runs for the default tier and for the highest tier. The first case uses
// Dependabot and the second one Renovate, so both update tools are covered.
// The scripts for the ruleset and the labels run as a dry run against a
// stand-in for the GitHub CLI. Nothing reaches GitHub.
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
  rmSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { extname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'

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
    has: ['.github/dependabot.yml', '.mcp.json', 'CLAUDE.md'],
    hasNot: [
      'renovate.json',
      'SECURITY.md',
      '.github/CODEOWNERS',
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
    name: 'the advanced tier with Renovate',
    parameters: [
      `projectName=${projectName}`,
      'tier=advanced',
      'updater=renovate',
      'securityContact=mailto:security@example.com',
      'defaultOwner=@example-org/maintainers'
    ],
    workflows: [
      'dependency-scan.yml',
      'format-check.yml',
      'license-check.yml',
      'required-check.yml',
      'secret-scan.yml',
      'workflow-hygiene.yml'
    ],
    zizmorFiles: 6,
    has: [
      'renovate.json',
      'SECURITY.md',
      '.github/CODEOWNERS',
      '.git-blame-ignore-revs',
      'docs/architecture/01-introduction-and-goals.md',
      'eng/tasks/lint.d/60-link-check.ps1',
      'eng/security/license-check.ps1'
    ],
    hasNot: ['.github/dependabot.yml'],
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
        let result = runLuna(
          'install',
          `${starter}@1.0.0`,
          '--scripts',
          'skip',
          ...scenario.parameters.flatMap((value) => ['--parameter', value])
        )
        assert.equal(result.exitCode, 0, result.output)
        // The instruction of the starter names the steps that the install
        // does not do.
        assert.match(result.output, /After the first push/)
        assert.match(result.output, /apply-ruleset\.ps1 -Apply/)
        assert.match(result.output, /sync-labels\.ps1 -Apply/)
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

        // The format check of the first pull request passes on the commit.
        result = pwsh(repository, 'eng/github/format-check.ps1')
        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /the format task changed no file/)

        // The workflow check passes over every installed workflow.
        result = pwsh(repository, 'eng/github/workflow-hygiene.ps1')
        assert.equal(result.exitCode, 0, result.output)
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
