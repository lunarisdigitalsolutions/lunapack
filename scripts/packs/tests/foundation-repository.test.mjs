// Installs the foundation-repository composite into a new Git repository,
// installs the Node packages, and makes real commits. This proves that the
// Git hooks the composite sets up let a commit through, and that they reject
// a commit message that is not a conventional commit.
//
// The test downloads packages from the npm registry, so it is slower than the
// other pack tests and has its own file. Set LUNA_CLI to the Luna executable.
// Without it the tests are skipped locally and fail in CI.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  appendFileSync,
  cpSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'

import { loadConfig } from '../generate-catalog.mjs'

const composite = 'foundation-repository'
const catalogFolder = loadConfig().catalogFolder
const catalogCopy = '.catalog'
const luna = process.env.LUNA_CLI ? resolve(process.env.LUNA_CLI) : null
const skip = luna ? false : 'LUNA_CLI is not set'
const minutes = 60_000

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true, maxRetries: 5 })
  }
})

function run(folder, command, args, options = {}) {
  const environment = { ...process.env, NO_COLOR: '1', ...options.env }
  // Husky runs no hook when this variable is "0".
  delete environment.HUSKY
  const result = spawnSync(command, args, {
    cwd: folder,
    encoding: 'utf8',
    env: environment,
    input: '',
    shell: options.shell ?? false,
    timeout: 5 * minutes
  })
  if (result.error) {
    throw result.error
  }
  return {
    exitCode: result.status,
    output: `${result.stdout}${result.stderr}`.trim()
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

// A new Git repository with the composite installed and no commit yet.
// Scripts are skipped, so the packages come from package.json alone.
function createRepository() {
  const root = mkdtempSync(join(tmpdir(), 'luna-foundation-'))
  temporaryFolders.push(root)
  const repository = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(repository)
  mkdirSync(profile)
  git(repository, 'init', '--quiet', '--initial-branch', 'main')
  git(repository, 'config', 'user.name', 'Fixture')
  git(repository, 'config', 'user.email', 'fixture@example.com')
  git(repository, 'config', 'commit.gpgsign', 'false')
  // A local source must be inside the project. It is not part of the
  // repository under test, so Git does not see it.
  cpSync(catalogFolder, join(repository, catalogCopy), { recursive: true })
  appendFileSync(
    join(repository, '.git', 'info', 'exclude'),
    `${catalogCopy}/\n`
  )
  const lunaOptions = { env: { LUNAPACK_USER_PROFILE: profile } }
  for (const args of [
    ['init'],
    ['sources', 'add', 'local', 'catalog', catalogCopy],
    ['install', composite, '--scripts', 'skip', '--skip-instructions']
  ]) {
    runOrFail(repository, luna, [...args, '--suppress-next-steps'], lunaOptions)
  }
  return repository
}

function commit(repository, message) {
  return run(repository, 'git', ['commit', '--message', message])
}

function commitCount(repository) {
  const result = run(repository, 'git', ['rev-list', '--count', 'HEAD'])
  return result.exitCode === 0 ? Number(result.output) : 0
}

describe(`commits after ${composite} is installed`, () => {
  it('requires the Luna CLI in CI', () => {
    assert.ok(luna || !process.env.CI, 'Set LUNA_CLI to the Luna executable.')
  })

  it(
    'accepts a conventional commit and rejects another message',
    {
      skip,
      timeout: 15 * minutes
    },
    () => {
      const repository = createRepository()

      // On Windows, npm is a command file that only a shell can start.
      runOrFail(repository, 'npm install --no-audit --no-fund', [], {
        shell: true
      })

      assert.equal(
        git(repository, 'config', 'core.hooksPath'),
        '.husky/_',
        'The package install did not enable the Husky hooks.'
      )
      assert.ok(
        existsSync(join(repository, 'node_modules')),
        'The package install created no node_modules folder.'
      )

      git(repository, 'add', '--all')
      const staged = git(repository, 'diff', '--cached', '--name-only').split(
        /\r?\n/
      )
      assert.ok(staged.includes('package.json'), 'package.json is not staged.')
      assert.deepEqual(
        staged.filter((path) => path.startsWith('node_modules/')),
        [],
        'Files in node_modules are staged.'
      )

      const rejected = commit(repository, 'added the foundation')
      assert.notEqual(
        rejected.exitCode,
        0,
        `A message that is not a conventional commit was accepted:\n${rejected.output}`
      )
      assert.match(rejected.output, /type may not be empty/)
      assert.equal(commitCount(repository), 0)

      const accepted = commit(repository, 'feat: Add the repository foundation')
      assert.equal(accepted.exitCode, 0, accepted.output)
      assert.equal(commitCount(repository), 1)

      // A later commit runs lint-staged with a commit to compare with.
      appendFileSync(join(repository, 'README.md'), '\nMore text.\n')
      git(repository, 'add', '--all')
      const second = commit(repository, 'docs: Describe the repository')
      assert.equal(second.exitCode, 0, second.output)
      assert.equal(commitCount(repository), 2)
      assert.equal(git(repository, 'status', '--porcelain'), '')
    }
  )

  it(
    'gives lint-staged a configuration that other packs can extend',
    {
      skip
    },
    () => {
      const repository = createRepository()

      const manifest = JSON.parse(
        readFileSync(join(repository, 'package.json'), 'utf8')
      )

      // lint-staged stops a commit when its configuration is missing or
      // empty, and a task must be a string or a list of strings.
      const tasks = Object.entries(manifest['lint-staged'] ?? {})
      assert.ok(tasks.length > 0, 'package.json has no lint-staged task.')
      for (const [pattern, task] of tasks) {
        assert.equal(typeof task, 'string', `The task of "${pattern}".`)
      }
      for (const name of [
        'husky',
        'lint-staged',
        '@commitlint/cli',
        '@commitlint/config-conventional'
      ]) {
        assert.ok(
          manifest.devDependencies?.[name],
          `package.json does not list ${name}.`
        )
      }
    }
  )
})
