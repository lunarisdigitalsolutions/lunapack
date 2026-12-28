// Installs the foundation-web-quality composite, installs the Node packages,
// and runs the root lint and format tasks. This proves that the installed
// files pass their own checks, and that every tool fails the lint task on one
// mistake.
//
// Each language has one case with one "npm install". The TypeScript case
// installs the foundation next to starter-repository. The JavaScript case
// starts with an empty repository, proves that TypeScript is not installed,
// and makes real commits through the pre-commit hook.
//
// The last cases need no packages: a repository that has its own
// configuration files, and the order of the lint-staged tasks.
//
// The test downloads packages from the npm registry. Set LUNA_CLI to the Luna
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
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'

import { loadConfig } from '../generate-catalog.mjs'

const composite = 'foundation-web-quality'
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
const typeScriptFiles = [
  'tsconfig.json',
  'tsconfig.base.json',
  'eng/tasks/lint.d/20-typescript.ps1'
]

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true, maxRetries: 5 })
  }
})

function run(folder, command, args, options = {}) {
  const result = spawnSync(command, args, {
    cwd: folder,
    encoding: 'utf8',
    env: { ...process.env, NO_COLOR: '1', ...options.env },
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
const read = (repository, path) => readFileSync(join(repository, path), 'utf8')
const readJson = (repository, path) => JSON.parse(read(repository, path))
const remove = (repository, path) =>
  rmSync(join(repository, path), { recursive: true, force: true })

function write(repository, path, content) {
  const target = join(repository, path)
  mkdirSync(dirname(target), { recursive: true })
  writeFileSync(target, content)
}

// A new Git repository with a Luna project and the catalog as its source.
function createRepository() {
  const root = mkdtempSync(join(tmpdir(), 'luna-web-quality-'))
  temporaryFolders.push(root)
  const repository = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(repository)
  mkdirSync(profile)
  git(repository, 'init', '--quiet', '--initial-branch', 'main')
  git(repository, 'config', 'user.name', 'Fixture')
  git(repository, 'config', 'user.email', 'fixture@example.com')
  git(repository, 'config', 'commit.gpgsign', 'false')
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

function install(runLuna, pack, ...parameters) {
  const result = runLuna(
    'install',
    pack,
    '--scripts',
    'skip',
    '--skip-instructions',
    ...parameters.flatMap((parameter) => ['--parameter', parameter])
  )
  assert.equal(result.exitCode, 0, `Installing ${pack}:\n${result.output}`)
}

// On Windows, npm is a command file that only a shell can start.
const installPackages = (repository) =>
  runOrFail(repository, 'npm install --no-audit --no-fund', [], {
    shell: true
  })

const script = (repository, path, ...args) =>
  run(repository, 'pwsh', [
    '-NoLogo',
    '-NoProfile',
    '-File',
    join(repository, path),
    ...args
  ])

function assertLintPasses(repository, ...args) {
  const result = script(repository, 'lint.ps1', ...args)
  assert.equal(result.exitCode, 0, result.output)
  return result.output
}

// The mistake must fail the step of its own tool, not an earlier one.
function assertLintFails(repository, step, report, ...args) {
  const { exitCode, output } = script(repository, 'lint.ps1', ...args)
  assert.notEqual(exitCode, 0, `lint passed:\n${output}`)
  assert.match(output, report)
  assert.match(output, new RegExp(`lint: ${step}\\.ps1 failed`))
}

function assertEachMistakeFails(repository, mistakes) {
  for (const { file, content, step, report } of mistakes) {
    write(repository, file, content)
    assertLintFails(repository, step, report)
    remove(repository, file)
  }
}

const page = (body) => `<!doctype html>
<html lang="en">
  <head>
    <meta charset="utf-8" />
    <title>Sample</title>
  </head>
  <body>
${body}
  </body>
</html>
`

const cleanFiles = {
  'src/style.css': '.card {\n  color: #333;\n}\n',
  'src/theme.scss':
    '$gap: 1rem;\n\n.card {\n  // Space around the text\n  padding: $gap;\n}\n',
  'index.html': page('    <img src="logo.png" alt="Company logo" />')
}

// Mistakes of the tools that both languages have.
const sharedMistakes = [
  {
    file: 'src/mistake.css',
    content: '.card {\n  color: #ggg;\n}\n',
    step: '30-stylelint',
    report: /declaration-property-value-no-unknown/
  },
  {
    file: 'src/mistake.scss',
    content: '@mixin BadName {\n  color: #333;\n}\n',
    step: '30-stylelint',
    report: /scss\/at-mixin-pattern/
  },
  {
    file: 'mistake.html',
    content: page('    <p id="same">One</p>\n    <p id="same">Two</p>'),
    step: '35-html',
    report: /no-dup-id/
  },
  {
    file: 'mistake.html',
    content: page('    <img src="logo.png" />'),
    step: '35-html',
    report: /wcag\/h37/
  }
]

describe(composite, () => {
  it('requires the Luna CLI and PowerShell in CI', () => {
    assert.ok(luna || !process.env.CI, 'Set LUNA_CLI to the Luna executable.')
    assert.ok(hasPwsh || !process.env.CI, 'Install PowerShell 7 (pwsh).')
  })

  // An older npm ignores min-release-age and strict-allow-scripts, so the
  // installs below would pass without testing the npm policy.
  it('runs with an npm that honours the npm policy', () => {
    const { output } = runOrFail(tmpdir(), 'npm --version', [], {
      shell: true
    })
    const [major, minor] = output.split('.').map(Number)
    assert.ok(
      major > 11 || (major === 11 && minor >= 16),
      `npm ${output} ignores settings of the policy. Use 11.16.0 or later.`
    )
  })

  it(
    'checks a TypeScript project next to starter-repository',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, 'starter-repository', 'projectName=Fixture')
      install(runLuna, composite, 'tier=core')
      remove(repository, catalogCopy)
      installPackages(repository)

      // Without a TypeScript file there is nothing to check, and tsc would
      // report that as an error.
      assertLintPasses(repository)

      for (const [path, content] of Object.entries(cleanFiles)) {
        write(repository, path, content)
      }
      write(
        repository,
        'src/greet.ts',
        "export function greet(name: string): string {\n  return 'Hello ' + name\n}\n"
      )
      const clean = assertLintPasses(repository)
      for (const step of [
        '20-typescript',
        '25-eslint',
        '30-stylelint',
        '35-html',
        '40-markdown',
        '50-cspell'
      ]) {
        assert.match(clean, new RegExp(`lint: ${step}\\.ps1`))
      }
      assert.doesNotMatch(clean, /does not set "strict"/)

      assertEachMistakeFails(repository, [
        {
          file: 'src/mistake.ts',
          content: "export const count: number = 'one'\n",
          step: '20-typescript',
          report: /TS2322/
        },
        // An option of tsconfig.base.json that "strict" does not include.
        {
          file: 'src/mistake.ts',
          content: 'export const first = (list: string[]): string => list[0]\n',
          step: '20-typescript',
          report: /TS2322/
        },
        {
          file: 'src/mistake.ts',
          content: 'export const parse = (value: any): unknown => value\n',
          step: '25-eslint',
          report: /no-explicit-any/
        },
        // A rule that needs the types.
        {
          file: 'src/mistake.ts',
          content: 'export function start(): void {\n  Promise.resolve(1)\n}\n',
          step: '25-eslint',
          report: /no-floating-promises/
        },
        ...sharedMistakes
      ])

      // A project that keeps its own tsconfig.json is checked with its own
      // options, and the step says that they are not strict.
      const tsconfig = read(repository, 'tsconfig.json')
      const loose = { compilerOptions: { strict: false, noEmit: true } }
      write(repository, 'tsconfig.json', JSON.stringify(loose))
      const own = script(repository, 'eng/tasks/Invoke-Task.ps1', 'lint', '.')
      assert.match(own.output, /tsconfig\.json does not set "strict"/)
      assert.doesNotMatch(own.output, /20-typescript\.ps1 failed/)

      // A tsconfig.json that only has references is followed.
      write(repository, 'tsconfig.app.json', tsconfig)
      write(
        repository,
        'tsconfig.json',
        '{ "files": [], "references": [{ "path": "./tsconfig.app.json" }] }\n'
      )
      write(repository, 'src/mistake.ts', "export const n: number = 'one'\n")
      assertLintFails(repository, '20-typescript', /TS2322/)
      remove(repository, 'src/mistake.ts')
      remove(repository, 'tsconfig.app.json')
      write(repository, 'tsconfig.json', tsconfig)
      assertLintPasses(repository)

      // A staged deletion alone among the TypeScript files is checked too:
      // the file that stays imports the deleted one.
      write(repository, 'src/name.ts', "export const name = 'Ada'\n")
      write(
        repository,
        'src/use.ts',
        "import { name } from './name'\n\nexport const user = name\n"
      )
      git(repository, 'add', '--all')
      git(
        repository,
        'commit',
        '--quiet',
        '--no-gpg-sign',
        '-m',
        'build: Add the base'
      )
      git(repository, 'rm', '--quiet', 'src/name.ts')
      write(repository, 'src/style.css', '.card {\n  color: #444;\n}\n')
      git(repository, 'add', 'src/style.css')
      assertLintFails(repository, '20-typescript', /TS2307/, '-Scope', 'staged')
      remove(repository, 'src/use.ts')

      // Git sees no file that the compiler wrote.
      const files = git(
        repository,
        'ls-files',
        '--others',
        '--exclude-standard'
      )
      assert.doesNotMatch(files, /\.tsbuildinfo|src\/.*\.js/)
    }
  )

  it(
    'checks a JavaScript project without TypeScript',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, composite, 'language=javascript')
      remove(repository, catalogCopy)

      // The signature check cannot run before the packages are installed.
      const signatures = 'eng/security/npm-signatures.ps1'
      const early = script(repository, signatures)
      assert.equal(early.exitCode, 2, early.output)
      installPackages(repository)
      const signed = script(repository, signatures)
      assert.equal(signed.exitCode, 0, signed.output)
      assert.match(signed.output, /every installed package has a valid/)

      for (const path of typeScriptFiles) {
        assert.ok(!existsSync(join(repository, path)), `${path} exists.`)
      }
      const packages = Object.keys(
        readJson(repository, 'package-lock.json').packages
      )
      assert.deepEqual(
        packages.filter((path) =>
          /(^|\/)(typescript|typescript-eslint|@typescript-eslint\/[^/]+)$/.test(
            path
          )
        ),
        []
      )
      assert.doesNotMatch(read(repository, 'eslint.base.mjs'), /tseslint/)

      for (const [path, content] of Object.entries(cleanFiles)) {
        write(repository, path, content)
      }
      write(
        repository,
        'src/greet.js',
        "export function greet(name) {\n  return 'Hello ' + name\n}\n"
      )
      assertLintPasses(repository)

      assertEachMistakeFails(repository, [
        {
          file: 'src/mistake.js',
          content: 'export const value = missing\n',
          step: '25-eslint',
          report: /no-undef/
        },
        {
          file: 'src/mistake.js',
          content:
            '// eslint-disable-next-line no-undef\nexport const value = missing\n',
          step: '25-eslint',
          report: /require-description/
        },
        ...sharedMistakes
      ])

      // A warning fails the task. The project adds the rule in its own file.
      const config = read(repository, 'eslint.config.mjs')
      write(
        repository,
        'eslint.config.mjs',
        config.replace(
          'defineConfig(base)',
          "defineConfig(base, { rules: { 'no-console': 'warn' } })"
        )
      )
      write(repository, 'src/log.js', "console.log('started')\n")
      assertLintFails(repository, '25-eslint', /warning.*no-console/)
      remove(repository, 'src/log.js')
      write(repository, 'eslint.config.mjs', config)

      // Git ignores the file, so no step reads it.
      appendFileSync(join(repository, '.gitignore'), 'generated/\n')
      write(repository, 'generated/mistake.js', 'missing()\n')
      write(repository, 'generated/mistake.html', '<p>text</div>\n')
      assertLintPasses(repository)

      // A framework template that the project excludes, alone in the scope and
      // next to other files.
      write(repository, '.htmlvalidateignore', '*.component.html\n')
      write(repository, 'a.component.html', '<p (click)="go()">Go</div>\n')
      appendFileSync(join(repository, '.prettierignore'), '*.component.html\n')
      assertLintPasses(repository)
      git(repository, 'add', 'a.component.html')
      assertLintPasses(repository, '-Scope', 'staged')
      git(repository, 'rm', '--quiet', '--force', 'a.component.html')

      // The format task corrects files, in the staged scope only the staged
      // ones. The first name has characters that a pattern would interpret.
      const unformatted = 'export const list = [1,2];\n'
      write(repository, 'src/[id] page.js', unformatted)
      write(repository, 'src/other.js', unformatted)
      write(repository, 'src/wide.css', '.a{color:#FFFFFF}\n')
      write(repository, 'wide.html', page('  <p>Text</p>'))
      assertLintFails(repository, '25-eslint', /other\.js/)
      git(repository, 'add', 'src/[id] page.js')
      const staged = script(repository, 'format.ps1', '-Scope', 'staged')
      assert.equal(staged.exitCode, 0, staged.output)
      assert.equal(
        read(repository, 'src/[id] page.js'),
        'export const list = [1, 2]\n'
      )
      assert.equal(read(repository, 'src/other.js'), unformatted)
      const all = script(repository, 'format.ps1')
      assert.equal(all.exitCode, 0, all.output)
      assert.equal(
        read(repository, 'src/wide.css'),
        '.a {\n  color: #fff;\n}\n'
      )
      assertLintPasses(repository)

      // The hook lets clean files through and corrects what it can.
      write(repository, 'src/hook.css', '.a{color:#FFFFFF}\n')
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'Add the sample')
      assert.equal(
        read(repository, 'src/hook.css'),
        '.a {\n  color: #fff;\n}\n'
      )
      assert.equal(git(repository, 'status', '--porcelain'), '')

      // It stops a commit with a finding of each adapter.
      for (const [file, content, report] of [
        ['src/bad.js', 'export const value = missing\n', /no-undef/],
        [
          'src/bad.css',
          '.a {\n  color: #ggg;\n}\n',
          /declaration-property-value-no-unknown/
        ],
        ['bad.md', '# Bad\n\nThis sentense is wrong.\n', /sentense/]
      ]) {
        write(repository, file, content)
        git(repository, 'add', file)
        const stopped = run(repository, 'git', ['commit', '--message', 'Bad'])
        assert.notEqual(stopped.exitCode, 0, stopped.output)
        assert.match(stopped.output, report)
        git(repository, 'rm', '--quiet', '--force', file)
      }
    }
  )

  it('keeps the configuration that a repository already has', { skip }, () => {
    const { repository, runLuna } = createRepository()
    const own = {
      'tsconfig.json': '{ "compilerOptions": { "strict": false } }\n',
      'eslint.config.mjs': 'export default []\n',
      'stylelint.config.mjs': 'export default { rules: {} }\n',
      '.nvmrc': '24\n'
    }
    for (const [path, content] of Object.entries(own)) {
      write(repository, path, content)
    }
    write(
      repository,
      '.npmrc',
      'registry=https://registry.example.com/\nsave-exact=false\n'
    )
    write(
      repository,
      'package.json',
      JSON.stringify({
        name: 'existing',
        scripts: { build: 'vite build' },
        dependencies: { example: '1.0.0' },
        devDependencies: { typescript: '5.9.2' },
        'lint-staged': { '*.svg': 'svgo' }
      })
    )
    install(runLuna, composite)
    const check = () => {
      for (const [path, content] of Object.entries(own)) {
        assert.equal(read(repository, path), content, `${path} changed.`)
      }
      const manifest = readJson(repository, 'package.json')
      assert.equal(manifest.name, 'existing')
      assert.equal(manifest.scripts.build, 'vite build')
      assert.deepEqual(manifest.dependencies, { example: '1.0.0' })
      assert.equal(manifest['lint-staged']['*.svg'], 'svgo')
      return manifest
    }
    // A package that both name gets the version of the pack, as the page says.
    assert.equal(check().devDependencies.typescript, '6.0.3')
    // npm uses the last value of a key, so the section of the pack wins.
    assert.match(
      read(repository, '.npmrc'),
      /^registry=.*\nsave-exact=false\n# BEGIN Lunapack npm policy\n[^]*save-exact=true\n/
    )

    const result = runLuna(
      'uninstall',
      composite,
      '--scripts',
      'skip',
      '--skip-instructions'
    )
    assert.equal(result.exitCode, 0, result.output)
    check()
    assert.equal(
      read(repository, '.npmrc').trim(),
      'registry=https://registry.example.com/\nsave-exact=false'
    )
    assert.ok(!existsSync(join(repository, 'eslint.base.mjs')))
  })

  it(
    'finds files of any case and needs no tool without files',
    { skip },
    () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, composite, 'language=javascript')
      remove(repository, catalogCopy)
      // No package is installed, and there is no CSS or HTML file.
      const step = (path) =>
        run(repository, 'pwsh', [
          '-NoLogo',
          '-NoProfile',
          '-Command',
          `& ./${path} ([pscustomobject]@{ Files = $null; RepositoryRoot = $PWD.Path; Scope = 'all' }); exit $LASTEXITCODE`
        ])
      for (const path of [
        'eng/tasks/lint.d/30-stylelint.ps1',
        'eng/tasks/format.d/30-stylelint.ps1',
        'eng/tasks/lint.d/35-html.ps1',
        'eng/tasks/format.d/35-html.ps1'
      ]) {
        const result = step(path)
        assert.equal(result.exitCode, 0, `${path}:\n${result.output}`)
      }
      // An upper case name is found, so the step asks for the missing package.
      write(repository, 'INDEX.HTML', '<p>text</p>\n')
      const found = step('eng/tasks/lint.d/35-html.ps1')
      assert.notEqual(found.exitCode, 0, found.output)
      assert.match(found.output, /'html-validate' is not installed/)
    }
  )

  // Luna leaves merged JSON values. The page says what to remove by hand, and
  // this pins what it says.
  it('leaves the entries that the page says to remove', { skip }, () => {
    const { repository, runLuna } = createRepository()
    install(runLuna, 'starter-repository', 'projectName=Fixture')
    const before = readJson(repository, 'package.json')
    install(runLuna, composite)
    const result = runLuna(
      'uninstall',
      composite,
      '--scripts',
      'skip',
      '--skip-instructions'
    )
    assert.equal(result.exitCode, 0, result.output)

    for (const path of ['eslint.config.mjs', 'stylelint.config.mjs']) {
      assert.ok(!existsSync(join(repository, path)), `${path} exists.`)
    }
    // The hook of starter-repository stays, so lint-staged still runs.
    assert.ok(existsSync(join(repository, '.husky/pre-commit.d')))
    const after = readJson(repository, 'package.json')
    const added = (key) =>
      Object.keys(after[key]).filter((name) => !(name in before[key]))
    const entries = added('lint-staged')
    assert.deepEqual(entries.sort(), [
      '*.css',
      '*.html',
      '*.md',
      '*.scss',
      '*.{js,mjs,cjs,jsx}',
      '*.{ts,tsx,mts,cts}'
    ])
    const page = readFileSync(
      new URL(
        '../../../docs/developer/packs/reference/packs/foundation-web-quality.md',
        import.meta.url
      ),
      'utf8'
    )
    for (const name of [...entries, ...added('devDependencies')]) {
      assert.ok(page.includes(`\`${name}\``), `The page lacks ${name}.`)
    }
  })

  // lint-staged runs the tasks of different patterns at the same time, so
  // two tools that write one file must be in one list.
  for (const order of [
    ['lint-staged-quality', composite],
    [composite, 'lint-staged-quality']
  ]) {
    it(
      `writes each file type from one list: ${order.join(', then ')}`,
      { skip },
      () => {
        const { repository, runLuna } = createRepository()
        for (const pack of order) {
          install(runLuna, pack)
        }
        const tasks = readJson(repository, 'package.json')['lint-staged']
        for (const pattern of ['*.css', '*.scss']) {
          assert.deepEqual(tasks[pattern], [
            'stylelint --fix --max-warnings 0 --allow-empty-input',
            'prettier --write'
          ])
        }
        assert.match(tasks['*.md'].join(), /^cspell lint /)
        // Only one list for each extension has a tool that writes files.
        for (const extension of ['css', 'scss', 'md', 'js', 'ts', 'html']) {
          const patterns = Object.keys(tasks).filter(
            (pattern) =>
              pattern.split(/[^a-z]+/).includes(extension) &&
              /--write|--fix/.test([tasks[pattern]].flat().join())
          )
          assert.equal(
            patterns.length,
            1,
            `${extension}: ${patterns.join(' ')}`
          )
        }
      }
    )
  }
})
