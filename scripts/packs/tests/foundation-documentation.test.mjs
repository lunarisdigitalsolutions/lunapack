// Installs the foundation-documentation composite into a new Git repository,
// installs the Node packages, and runs the root lint and format tasks. This
// proves that the files the packs install pass their own checks, that each
// check fails on a real mistake, that the staged scope looks only at staged
// files, and that the format task corrects a file.
//
// It also installs the composite together with foundation-repository, in both
// orders, because the two share README.md, package.json, .gitignore, and the
// task step folders.
//
// The test downloads packages from the npm registry, so it is slower than the
// other pack tests and has its own file. Set LUNA_CLI to the Luna executable.
// The tasks need PowerShell 7 (pwsh). Without either, the tests are skipped
// locally and fail in CI.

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
import { dirname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'

import { loadConfig } from '../generate-catalog.mjs'

const composite = 'foundation-documentation'
const repositoryFoundation = 'foundation-repository'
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
const lifecycle = ['--scripts', 'skip', '--skip-instructions']

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true, maxRetries: 5 })
  }
})

function run(folder, command, args, options = {}) {
  const environment = { ...process.env, NO_COLOR: '1', ...options.env }
  // The link check must stay offline, whatever the caller has set.
  delete environment.LINK_CHECK_EXTERNAL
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

// A new Git repository with a Luna project and the catalog as its source.
function createRepository() {
  const root = mkdtempSync(join(tmpdir(), 'luna-documentation-'))
  temporaryFolders.push(root)
  const repository = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(repository)
  mkdirSync(profile)
  git(repository, 'init', '--quiet', '--initial-branch', 'main')
  git(repository, 'config', 'user.name', 'Fixture')
  git(repository, 'config', 'user.email', 'fixture@example.com')
  git(repository, 'config', 'commit.gpgsign', 'false')
  // The tests write files with LF line endings and compare them after Git
  // and the tools touched them.
  git(repository, 'config', 'core.autocrlf', 'false')
  // A local source must be inside the project. It is not part of the
  // repository under test, so Git does not see it.
  cpSync(catalogFolder, join(repository, catalogCopy), { recursive: true })
  appendFileSync(
    join(repository, '.git', 'info', 'exclude'),
    `${catalogCopy}/\n`
  )
  const lunaOptions = { env: { LUNAPACK_USER_PROFILE: profile } }
  const runLuna = (...args) =>
    run(repository, luna, [...args, '--suppress-next-steps'], lunaOptions)
  for (const args of [
    ['init'],
    ['sources', 'add', 'local', 'catalog', catalogCopy]
  ]) {
    const result = runLuna(...args)
    assert.equal(result.exitCode, 0, result.output)
  }
  return { repository, runLuna }
}

function install(runLuna, pack, ...parameters) {
  const result = runLuna(
    'install',
    pack,
    ...lifecycle,
    ...parameters.flatMap((parameter) => ['--parameter', parameter])
  )
  assert.equal(result.exitCode, 0, `Installing ${pack}:\n${result.output}`)
}

function uninstall(runLuna, pack) {
  const result = runLuna('uninstall', pack, ...lifecycle)
  assert.equal(result.exitCode, 0, `Uninstalling ${pack}:\n${result.output}`)
}

// The tools must not check the copy of the catalog, and Luna does not need it
// after the install.
function removeCatalog(repository) {
  rmSync(join(repository, catalogCopy), { recursive: true, force: true })
}

function installPackages(repository) {
  // On Windows, npm is a command file that only a shell can start.
  runOrFail(repository, 'npm install --no-audit --no-fund', [], {
    shell: true
  })
}

function task(repository, name, ...args) {
  return run(repository, 'pwsh', [
    '-NoLogo',
    '-NoProfile',
    '-File',
    join(repository, `${name}.ps1`),
    ...args
  ])
}

function write(repository, path, content) {
  const target = join(repository, path)
  mkdirSync(dirname(target), { recursive: true })
  writeFileSync(target, content)
}

function assertLintPasses(repository, ...args) {
  const result = task(repository, 'lint', ...args)
  assert.equal(result.exitCode, 0, result.output)
  return result
}

function assertLintFails(repository, pattern, ...args) {
  const result = task(repository, 'lint', ...args)
  assert.notEqual(result.exitCode, 0, `lint passed:\n${result.output}`)
  assert.match(result.output, pattern)
}

// Every file below the folder, with forward slashes, without Luna's state,
// the catalog copy, and what Git and the package manager keep.
function listFiles(repository, folder = '') {
  const ignored = new Set([
    '.git',
    'node_modules',
    catalogCopy,
    'lunapack.yml',
    'lunapack-lock.yml',
    'package-lock.json'
  ])
  const files = []
  for (const entry of readdirSync(join(repository, folder), {
    withFileTypes: true
  })) {
    const path = folder ? `${folder}/${entry.name}` : entry.name
    if (ignored.has(path)) {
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

describe(`checks after ${composite} is installed`, () => {
  it('requires the Luna CLI and PowerShell in CI', () => {
    assert.ok(luna || !process.env.CI, 'Set LUNA_CLI to the Luna executable.')
    assert.ok(hasPwsh || !process.env.CI, 'Install PowerShell 7 (pwsh).')
  })

  it(
    'passes its own checks and fails on real mistakes',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      // A repository has a README with a title before it gets documentation.
      write(repository, 'README.md', '# Fixture repository\n\n')
      install(runLuna, composite, 'tier=core')
      removeCatalog(repository)
      installPackages(repository)

      // Everything that the packs installed passes every check.
      const clean = assertLintPasses(repository)
      for (const step of [
        '40-markdown.ps1',
        '50-cspell.ps1',
        '60-link-check.ps1'
      ]) {
        assert.match(clean.output, new RegExp(`lint: ${step}`))
      }
      assert.match(clean.output, /3 step\(s\) succeeded/)

      git(repository, 'add', '--all')
      const staged = git(repository, 'diff', '--cached', '--name-only').split(
        /\r?\n/
      )
      assert.ok(staged.includes('docs/index.md'), 'docs/index.md is missing.')
      assert.deepEqual(
        staged.filter((path) => path.startsWith('node_modules/')),
        [],
        'Files in node_modules are staged.'
      )
      git(
        repository,
        'commit',
        '--quiet',
        '--message',
        'docs: Add the skeleton'
      )

      // A misspelled word.
      write(
        repository,
        'docs/spelling.md',
        '# Spelling\n\nThis sentense is wrong.\n'
      )
      assertLintFails(repository, /Unknown word \(sentense\)/)
      // The staged scope does not see a file that is not staged.
      assertLintPasses(repository, '-Scope', 'staged')
      git(repository, 'add', 'docs/spelling.md')
      assertLintFails(
        repository,
        /Unknown word \(sentense\)/,
        '-Scope',
        'staged'
      )
      git(repository, 'rm', '--quiet', '--cached', 'docs/spelling.md')
      rmSync(join(repository, 'docs/spelling.md'))

      // A word that the project dictionary allows.
      write(repository, 'docs/spelling.md', '# Spelling\n\nWe sell Zorbix.\n')
      assertLintFails(repository, /Unknown word \(Zorbix\)/)
      appendFileSync(join(repository, 'cspell-dictionary.txt'), 'Zorbix\n')
      assertLintPasses(repository)
      rmSync(join(repository, 'docs/spelling.md'))

      // A link to a file that does not exist.
      write(
        repository,
        'docs/links.md',
        '# Links\n\nSee the [page](missing-page.md).\n'
      )
      assertLintFails(repository, /Cannot find file `missing-page\.md`/)
      assertLintPasses(repository, '-Scope', 'staged')
      git(repository, 'add', 'docs/links.md')
      assertLintFails(
        repository,
        /Cannot find file `missing-page\.md`/,
        '-Scope',
        'staged'
      )
      git(repository, 'rm', '--quiet', '--cached', 'docs/links.md')

      // A link to a heading that another file does not have.
      write(
        repository,
        'docs/links.md',
        '# Links\n\nSee the [section](index.md#no-such-heading).\n'
      )
      assertLintFails(
        repository,
        /Cannot find heading for `#no-such-heading` in `index\.md`/
      )

      // A link to another site is not checked.
      write(
        repository,
        'docs/links.md',
        '# Links\n\nSee the [site](https://example.invalid/nothing).\n'
      )
      assertLintPasses(repository)
      rmSync(join(repository, 'docs/links.md'))

      // A markdownlint rule: a heading level is skipped.
      write(repository, 'docs/style.md', '# Style\n\n### Skipped level\n')
      assertLintFails(repository, /MD001/)
      assertLintPasses(repository, '-Scope', 'staged')
      git(repository, 'add', 'docs/style.md')
      assertLintFails(repository, /MD001/, '-Scope', 'staged')
      git(repository, 'rm', '--quiet', '--cached', 'docs/style.md')
      rmSync(join(repository, 'docs/style.md'))

      // The format task corrects what the lint task reports. The file name
      // has a space, and the second file is not staged.
      const unformatted =
        '# Format\n\n| a | b |\n|---|---|\n| long cell | x |\n\n*  item\n'
      write(repository, 'docs/format me.md', unformatted)
      write(repository, 'docs/not staged.md', unformatted)
      assertLintFails(repository, /docs\/format me\.md/)
      git(repository, 'add', 'docs/format me.md')
      const scoped = task(repository, 'format', '-Scope', 'staged')
      assert.equal(scoped.exitCode, 0, scoped.output)
      assert.equal(
        readFileSync(join(repository, 'docs/format me.md'), 'utf8'),
        '# Format\n\n| a         | b   |\n| --------- | --- |\n| long cell | x   |\n\n- item\n'
      )
      assert.equal(
        readFileSync(join(repository, 'docs/not staged.md'), 'utf8'),
        unformatted,
        'The staged scope formatted a file that is not staged.'
      )
      const all = task(repository, 'format')
      assert.equal(all.exitCode, 0, all.output)
      assert.notEqual(
        readFileSync(join(repository, 'docs/not staged.md'), 'utf8'),
        unformatted
      )
      assertLintPasses(repository)
    }
  )

  it(
    `passes its checks together with ${repositoryFoundation}`,
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      // The README pack writes the title, so it is installed first.
      install(runLuna, repositoryFoundation, 'tier=core', 'projectName=Fixture')
      install(runLuna, composite, 'tier=core')
      removeCatalog(repository)
      installPackages(repository)

      const clean = assertLintPasses(repository)
      assert.match(clean.output, /3 step\(s\) succeeded/)

      // The hooks of the repository foundation still let a commit through.
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'docs: Add foundations')
      assert.equal(git(repository, 'status', '--porcelain'), '')
    }
  )

  for (const order of [
    [repositoryFoundation, composite],
    [composite, repositoryFoundation]
  ]) {
    it(
      `installs and uninstalls with ${repositoryFoundation}: ${order.join(', then ')}`,
      { skip },
      () => {
        const { repository, runLuna } = createRepository()
        const before = listFiles(repository)
        for (const pack of order) {
          install(runLuna, pack, 'tier=core')
        }
        const installed = listFiles(repository)

        // Both wrote their part of every file that they share.
        const read = (path) => readFileSync(join(repository, path), 'utf8')
        for (const marker of [
          'Lunapack documentation pointer',
          'Lunapack repository tasks',
          'Lunapack repository overview'
        ]) {
          assert.match(read('README.md'), new RegExp(`BEGIN ${marker}`))
        }
        for (const marker of [
          'Lunapack documentation tool ignores',
          'Lunapack Node.js package ignores'
        ]) {
          assert.match(read('.gitignore'), new RegExp(`BEGIN ${marker}`))
        }
        const manifest = JSON.parse(read('package.json'))
        for (const name of [
          'cspell',
          'markdownlint-cli',
          'prettier',
          'remark-cli',
          'husky',
          'lint-staged',
          '@commitlint/cli'
        ]) {
          assert.ok(
            manifest.devDependencies?.[name],
            `package.json does not list ${name}.`
          )
        }
        assert.ok(existsSync(join(repository, 'eng/tasks/Invoke-Task.ps1')))

        // The first uninstall keeps what the other foundation still needs.
        uninstall(runLuna, order[0])
        const kept = order[1] === composite ? 'cspell.json' : '.editorconfig'
        assert.ok(existsSync(join(repository, kept)), `${kept} is missing.`)
        assert.ok(
          existsSync(join(repository, 'lint.ps1')),
          'The root tasks are gone while a foundation still uses them.'
        )

        uninstall(runLuna, order[1])
        assert.match(read('lunapack.yml'), /^packs: \[\]$/m)

        // Luna keeps files that received JSON, and files that only had
        // marked sections stay as empty files. Everything else is gone.
        const merged = new Set([
          'package.json',
          'cspell.json',
          '.remarkrc.json'
        ])
        for (const path of listFiles(repository)) {
          if (before.includes(path) || merged.has(path)) {
            continue
          }
          assert.ok(installed.includes(path), `${path} appeared on uninstall.`)
          assert.equal(
            read(path).trim(),
            '',
            `${path} still has pack content after uninstall.`
          )
        }
      }
    )
  }
})
