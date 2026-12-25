// Installs the foundation-documentation composite into a new Git repository,
// installs the Node packages, and runs the root lint and format tasks. This
// proves that the files the packs install into an empty repository pass their
// own checks, that each check fails on a real mistake, that every step works
// on the same files in every scope, and that the format task corrects a file.
//
// It also installs the composite together with foundation-repository, in both
// orders, because the two share README.md, package.json, .gitignore, and the
// task step folders. Each order runs the lint task and makes real commits
// through the pre-commit hook.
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
  return taskWith(repository, {}, name, ...args)
}

function taskWith(repository, options, name, ...args) {
  return run(
    repository,
    'pwsh',
    [
      '-NoLogo',
      '-NoProfile',
      '-File',
      join(repository, `${name}.ps1`),
      ...args
    ],
    options
  )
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

const read = (repository, path) => readFileSync(join(repository, path), 'utf8')

const stepFiles = [
  'docs-markdown-tasks/1.0.0/targets/eng/tasks/lint.d/40-markdown.ps1',
  'docs-markdown-tasks/1.0.0/targets/eng/tasks/format.d/40-markdown.ps1',
  'docs-cspell/1.0.0/targets/eng/tasks/lint.d/50-cspell.ps1',
  'docs-link-check/1.0.0/targets/eng/tasks/lint.d/60-link-check.ps1'
]

// One mistake for each lint step, so that a test can tell which step looked
// at a file. The task stops at the first step that fails.
const mistakes = [
  {
    step: 'markdownlint',
    content: '# Style\n\n### Skipped level\n',
    report: /MD001/
  },
  {
    step: 'cspell',
    content: '# Spelling\n\nThis sentense is wrong.\n',
    report: /Unknown word \(sentense\)/
  },
  {
    step: 'the link check',
    content: '# Links\n\nSee the [page](missing-page.md).\n',
    report: /Cannot find file `missing-page\.md`/
  }
]
const everyMistake =
  '# Mistakes\n\n### Skipped sentense\n\nSee the [page](missing-page.md).\n'
const unformatted =
  '# Format\n\n| a | b |\n|---|---|\n| long cell | x |\n\n*  item\n'
const formatted =
  '# Format\n\n| a         | b   |\n| --------- | --- |\n| long cell | x   |\n\n- item\n'

describe('the Markdown step scripts', () => {
  it('share one helper block, so that they select the same files', () => {
    const blocks = stepFiles.map((path) => {
      const text = readFileSync(join(catalogFolder, path), 'utf8')
      const start = text.indexOf('# The helper functions are the same')
      const end = text.search(/^\$/m)
      assert.ok(start > 0 && end > start, `${path} has no helper block.`)
      return text.slice(start, end)
    })
    for (const [index, block] of blocks.entries()) {
      assert.equal(block, blocks[0], `${stepFiles[index]} differs.`)
    }
  })
})

describe(`checks after ${composite} is installed`, () => {
  it('requires the Luna CLI and PowerShell in CI', () => {
    assert.ok(luna || !process.env.CI, 'Set LUNA_CLI to the Luna executable.')
    assert.ok(hasPwsh || !process.env.CI, 'Install PowerShell 7 (pwsh).')
  })

  it(
    'passes its own checks in an empty repository and fails on real mistakes',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      // The repository has no file at all. The documented command names the
      // project, and the README gets its title from that.
      install(runLuna, composite, 'tier=core', 'projectName=Fixture')
      removeCatalog(repository)
      installPackages(repository)
      assert.match(
        read(repository, 'README.md'),
        /^<!-- BEGIN Lunapack repository overview -->\n\n# Fixture\n/
      )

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

      // Each step reports its mistake, and the staged scope does not see a
      // file that is not staged.
      for (const { content, report } of mistakes) {
        write(repository, 'docs/mistake.md', content)
        assertLintFails(repository, report)
        assertLintPasses(repository, '-Scope', 'staged')
        git(repository, 'add', 'docs/mistake.md')
        assertLintFails(repository, report, '-Scope', 'staged')
        git(repository, 'rm', '--quiet', '--cached', 'docs/mistake.md')
        rmSync(join(repository, 'docs/mistake.md'))

        // A folder whose name starts with a dot is checked in every scope.
        write(repository, '.github/mistake.md', content)
        assertLintFails(repository, report)
        git(repository, 'add', '.github/mistake.md')
        assertLintFails(repository, report, '-Scope', 'staged')
        git(repository, 'rm', '--quiet', '--cached', '.github/mistake.md')
        rmSync(join(repository, '.github'), { recursive: true })
        assertLintPasses(repository)
      }

      // No step checks a file that Git ignores.
      appendFileSync(join(repository, '.gitignore'), 'generated/\n')
      write(repository, 'generated/mistake.md', everyMistake)
      assertLintPasses(repository)
      rmSync(join(repository, 'generated'), { recursive: true })

      // No step checks an installed package, also when Git does not ignore
      // node_modules. A part pack that is installed alone adds no ignore rule.
      writeFileSync(join(repository, '.gitignore'), '')
      assert.match(
        git(repository, 'status', '--porcelain', '--untracked-files=all'),
        /node_modules\/.+\.md/
      )
      assertLintPasses(repository)

      // No step checks a file whose extension is not lower case, in any
      // scope.
      write(repository, 'docs/MISTAKE.MD', everyMistake)
      assertLintPasses(repository)
      git(repository, 'add', 'docs/MISTAKE.MD')
      assertLintPasses(repository, '-Scope', 'staged')
      git(repository, 'rm', '--quiet', '--cached', 'docs/MISTAKE.MD')
      rmSync(join(repository, 'docs/MISTAKE.MD'))

      // A word that the project dictionary allows.
      write(repository, 'docs/spelling.md', '# Spelling\n\nWe sell Zorbix.\n')
      assertLintFails(repository, /Unknown word \(Zorbix\)/)
      appendFileSync(join(repository, 'cspell-dictionary.txt'), 'Zorbix\n')
      assertLintPasses(repository)

      // Only English is checked unless another language was selected.
      write(
        repository,
        'docs/spelling.md',
        '# Rechtschreibung\n\nDieser Satz ist richtig geschrieben.\n'
      )
      assertLintFails(repository, /Unknown word \(geschrieben\)/)
      rmSync(join(repository, 'docs/spelling.md'))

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

      // The format task corrects what the lint task reports. The file name
      // has a space, and the second file is not staged.
      write(repository, 'docs/format me.md', unformatted)
      write(repository, 'docs/not staged.md', unformatted)
      assertLintFails(repository, /docs\/format me\.md/)
      git(repository, 'add', 'docs/format me.md')
      const scoped = task(repository, 'format', '-Scope', 'staged')
      assert.equal(scoped.exitCode, 0, scoped.output)
      assert.equal(read(repository, 'docs/format me.md'), formatted)
      assert.equal(
        read(repository, 'docs/not staged.md'),
        unformatted,
        'The staged scope formatted a file that is not staged.'
      )
      const all = task(repository, 'format')
      assert.equal(all.exitCode, 0, all.output)
      assert.equal(read(repository, 'docs/not staged.md'), formatted)
      assertLintPasses(repository)
    }
  )

  // Luna appends its section directly below the last line of a file that
  // exists. This pins what follows from that, so that the pack page stays
  // true: one run of the format task is needed, and it stops uninstall.
  it(
    'needs the format task once when README.md existed before the install',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      write(repository, 'README.md', '# Fixture\n')
      install(runLuna, composite)
      installPackages(repository)
      assert.match(
        read(repository, 'README.md'),
        /^# Fixture\n<!-- BEGIN Lunapack repository overview -->\n\n## Purpose\n/
      )

      const first = task(repository, 'lint')
      assert.notEqual(first.exitCode, 0, `lint passed:\n${first.output}`)
      assert.match(first.output, /README\.md/)
      assert.doesNotMatch(first.output, /docs\//)

      const format = task(repository, 'format')
      assert.equal(format.exitCode, 0, format.output)
      assert.match(
        read(repository, 'README.md'),
        /^# Fixture\n\n<!-- BEGIN Lunapack repository overview -->\n\n## Purpose\n/
      )
      const clean = assertLintPasses(repository)
      assert.match(clean.output, /2 step\(s\) succeeded/)

      const result = runLuna('uninstall', composite, ...lifecycle)
      assert.notEqual(result.exitCode, 0, result.output)
      assert.match(result.output, /Managed target 'README\.md' has changed/)
    }
  )

  for (const order of [
    [repositoryFoundation, composite],
    [composite, repositoryFoundation]
  ]) {
    it(
      `passes its checks and commits with ${repositoryFoundation}: ${order.join(', then ')}`,
      { skip, timeout: 15 * minutes },
      () => {
        const { repository, runLuna } = createRepository()
        // The first install names the project. The README pack is then
        // installed, and a second install must not name the project again.
        install(runLuna, order[0], 'tier=core', 'projectName=Fixture')
        const before = listFiles(repository)
        const refused = runLuna(
          'install',
          order[1],
          ...lifecycle,
          '--parameter',
          'tier=core',
          '--parameter',
          'projectName=Fixture'
        )
        assert.notEqual(refused.exitCode, 0, refused.output)
        assert.match(
          refused.output,
          /Parameter 'projectName' is not declared by the resolved pack graph/
        )
        assert.deepEqual(listFiles(repository), before)
        install(runLuna, order[1], 'tier=core')
        removeCatalog(repository)
        installPackages(repository)

        const clean = assertLintPasses(repository)
        assert.match(clean.output, /3 step\(s\) succeeded/)

        // The hooks of the repository foundation let a commit through.
        git(repository, 'add', '--all')
        git(
          repository,
          'commit',
          '--quiet',
          '--message',
          'docs: Add foundations'
        )
        assert.equal(git(repository, 'status', '--porcelain'), '')

        // The pre-commit hook corrects a staged Markdown file.
        write(repository, 'docs/hook.md', '# Hook\n\n*  item\n')
        git(repository, 'add', 'docs/hook.md')
        git(repository, 'commit', '--quiet', '--message', 'docs: Add a page')
        assert.equal(read(repository, 'docs/hook.md'), '# Hook\n\n- item\n')
        assert.equal(git(repository, 'status', '--porcelain'), '')

        // The hook runs markdownlint before Prettier. It stops the commit on
        // a table that only Prettier can align, until the format task ran.
        write(repository, 'docs/table.md', unformatted)
        git(repository, 'add', 'docs/table.md')
        const commitTable = ['commit', '--message', 'docs: Add a table']
        const stopped = run(repository, 'git', commitTable)
        assert.notEqual(stopped.exitCode, 0, stopped.output)
        assert.match(stopped.output, /MD060/)
        const format = task(repository, 'format', '-Scope', 'staged')
        assert.equal(format.exitCode, 0, format.output)
        git(repository, 'add', 'docs/table.md')
        git(repository, ...commitTable)
        assert.equal(read(repository, 'docs/table.md'), formatted)
        // It runs neither the spelling check nor the link check.
        write(
          repository,
          'docs/unchecked.md',
          '# Unchecked\n\nThis sentense has a [missing page](missing-page.md).\n'
        )
        git(repository, 'add', 'docs/unchecked.md')
        git(repository, 'commit', '--quiet', '--message', 'docs: Add a page')
        assertLintFails(repository, /Unknown word \(sentense\)/)
      }
    )

    it(
      `installs and uninstalls with ${repositoryFoundation}: ${order.join(', then ')}`,
      { skip },
      () => {
        const { repository, runLuna } = createRepository()
        const before = listFiles(repository)
        install(runLuna, order[0], 'tier=core', 'projectName=Fixture')
        install(runLuna, order[1], 'tier=core')
        const installed = listFiles(repository)

        // Both wrote their part of every file that they share.
        const readFile = (path) => read(repository, path)
        assert.match(
          readFile('README.md'),
          /^<!-- BEGIN Lunapack repository overview -->\n\n# Fixture\n/
        )
        for (const marker of [
          'Lunapack documentation pointer',
          'Lunapack repository tasks',
          'Lunapack repository overview'
        ]) {
          assert.match(readFile('README.md'), new RegExp(`BEGIN ${marker}`))
        }
        for (const marker of [
          'Lunapack documentation tool ignores',
          'Lunapack Node.js package ignores'
        ]) {
          assert.match(readFile('.gitignore'), new RegExp(`BEGIN ${marker}`))
        }
        assert.match(
          readFile('docs/index.md'),
          /BEGIN Lunapack decision records link/
        )
        const manifest = JSON.parse(readFile('package.json'))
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
        assert.deepEqual(manifest['lint-staged']['*.{md,mdx}'], [
          'markdownlint --fix',
          'prettier --write'
        ])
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
        assert.match(readFile('lunapack.yml'), /^packs: \[\]$/m)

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
            readFile(path).trim(),
            '',
            `${path} still has pack content after uninstall.`
          )
        }
      }
    )
  }
})

describe('docs-cspell installed alone', () => {
  it('writes only its own keys for English', { skip }, () => {
    const { repository, runLuna } = createRepository()
    install(runLuna, 'docs-cspell')
    assert.deepEqual(
      Object.keys(JSON.parse(read(repository, 'cspell.json'))).sort(),
      ['dictionaries', 'dictionaryDefinitions', 'ignorePaths', 'words']
    )
    assert.deepEqual(
      Object.keys(JSON.parse(read(repository, 'package.json')).devDependencies),
      ['cspell']
    )
  })

  it(
    'checks English and German with additionalLanguages=de',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, 'docs-cspell', 'additionalLanguages=de')
      removeCatalog(repository)
      const settings = JSON.parse(read(repository, 'cspell.json'))
      assert.equal(settings.language, 'en,de')
      assert.deepEqual(settings.import, ['@cspell/dict-de-de/cspell-ext.json'])
      assert.ok(
        JSON.parse(read(repository, 'package.json')).devDependencies[
          '@cspell/dict-de-de'
        ]
      )
      installPackages(repository)

      // The files that the packs install are English and still pass.
      const clean = assertLintPasses(repository)
      assert.match(clean.output, /1 step\(s\) succeeded/)
      write(
        repository,
        'docs/sprachen.md',
        '# Sprachen\n\nDieser Satz ist richtig geschrieben.\n\nThis sentence is spelled correctly.\n'
      )
      assertLintPasses(repository)
      write(
        repository,
        'docs/falsch.md',
        '# Falsch\n\nDieser Satzz ist falsch.\n'
      )
      assertLintFails(repository, /Unknown word \(Satzz\)/)

      // Without Git, the step still finds the files and skips the packages.
      rmSync(join(repository, '.git'), { recursive: true, force: true })
      const isolated = { env: { GIT_CEILING_DIRECTORIES: dirname(repository) } }
      const withoutGit = taskWith(repository, isolated, 'lint')
      assert.notEqual(withoutGit.exitCode, 0, withoutGit.output)
      assert.match(withoutGit.output, /Unknown word \(Satzz\)/)
      assert.doesNotMatch(withoutGit.output, /node_modules/)
      rmSync(join(repository, 'docs/falsch.md'))
      const passes = taskWith(repository, isolated, 'lint')
      assert.equal(passes.exitCode, 0, passes.output)
    }
  )
})
