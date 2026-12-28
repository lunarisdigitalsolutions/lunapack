// Installs the foundation-web-testing composite, installs the Node packages,
// and runs what the packs install. This proves that the samples pass, that a
// mistake fails, and that the opt-in tiers run only when asked for.
//
// There are two cases with one "npm install" each. The first uses TypeScript
// and the core tier next to starter-repository and foundation-web-quality, and
// is the only one that downloads Chromium. The second uses JavaScript and the
// default tier in an empty repository.
//
// The last cases need no packages: the static server, the choice of the
// server for the end-to-end tests, and what uninstall leaves.
//
// The test downloads packages from the npm registry. Set LUNA_CLI to the Luna
// executable. The tasks need PowerShell 7 (pwsh). Without either, the tests
// are skipped locally and fail in CI.

import assert from 'node:assert/strict'
import { spawn, spawnSync } from 'node:child_process'
import { once } from 'node:events'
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
import { request } from 'node:http'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'

import { loadConfig } from '../generate-catalog.mjs'

const composite = 'foundation-web-testing'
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

// The variables that change what the packs do. The pipeline that runs this
// test sets some of them itself.
const neutral = {
  BUILD_REASON: '',
  E2E_BASE_URL: '',
  E2E_INSTALL_DEPS: '',
  E2E_PORT: '',
  E2E_SERVER: '',
  GITHUB_EVENT_NAME: '',
  SAMPLE_SERVICE_URL: '',
  TEST_DATABASE_URL: '',
  TEST_LIVE: ''
}

const temporaryFolders = []
const servers = []
after(() => {
  for (const server of servers) {
    server.kill()
  }
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true, maxRetries: 5 })
  }
})

function run(folder, command, args, options = {}) {
  const result = spawnSync(command, args, {
    cwd: folder,
    encoding: 'utf8',
    env: { ...process.env, ...neutral, NO_COLOR: '1', ...options.env },
    input: '',
    shell: options.shell ?? false,
    timeout: 5 * minutes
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

function assertPasses(result) {
  assert.equal(result.exitCode, 0, result.output)
  return result.output
}

function assertFails(result, report) {
  assert.notEqual(result.exitCode, 0, `It passed:\n${result.output}`)
  assert.match(result.output, report)
}

const read = (repository, path) => readFileSync(join(repository, path), 'utf8')
const readJson = (repository, path) => JSON.parse(read(repository, path))
const exists = (repository, path) => existsSync(join(repository, path))
const remove = (repository, path) =>
  rmSync(join(repository, path), { recursive: true, force: true })

function write(repository, path, content) {
  const target = join(repository, path)
  mkdirSync(dirname(target), { recursive: true })
  writeFileSync(target, content)
}

// A new Git repository with a Luna project and the catalog as its source.
function createRepository() {
  const root = mkdtempSync(join(tmpdir(), 'luna-web-testing-'))
  temporaryFolders.push(root)
  const repository = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(repository)
  mkdirSync(profile)
  for (const args of [
    ['init', '--quiet', '--initial-branch', 'main'],
    ['config', 'core.autocrlf', 'false']
  ]) {
    assertPasses(run(repository, 'git', args))
  }
  // A local source must be inside the project. Git does not see it.
  cpSync(catalogFolder, join(repository, catalogCopy), { recursive: true })
  appendFileSync(
    join(repository, '.git', 'info', 'exclude'),
    `${catalogCopy}/\n`
  )
  const runLuna = (...args) =>
    run(repository, luna, [...args, '--suppress-next-steps'], {
      env: { LUNAPACK_USER_PROFILE: profile }
    })
  assertPasses(runLuna('init'))
  assertPasses(runLuna('sources', 'add', 'local', 'catalog', catalogCopy))
  return { repository, runLuna }
}

const quiet = ['--scripts', 'skip', '--skip-instructions']
const install = (runLuna, pack, ...parameters) =>
  assertPasses(
    runLuna(
      'install',
      pack,
      ...quiet,
      ...parameters.flatMap((parameter) => ['--parameter', parameter])
    )
  )

// On Windows, npm is a command file that only a shell can start.
const npm = (repository, command, env) =>
  run(repository, `npm ${command}`, [], { shell: true, env })

const script = (repository, path, env) =>
  run(
    repository,
    'pwsh',
    ['-NoLogo', '-NoProfile', '-File', join(repository, path)],
    { env }
  )

// Starts a program and returns the first line that it writes.
async function start(folder, args) {
  const server = spawn(process.execPath, args, {
    cwd: folder,
    stdio: ['ignore', 'pipe', 'inherit']
  })
  servers.push(server)
  const [line] = await once(server.stdout.setEncoding('utf8'), 'data')
  return line.trim()
}

const page = (body) => `<!doctype html>
<html lang="en">
  <head>
    <meta charset="utf-8" />
    <title>Sample</title>
  </head>
  <body>
    <main>
      <h1>Sample</h1>
      ${body}
    </main>
  </body>
</html>
`

describe(composite, () => {
  it('requires the Luna CLI and PowerShell in CI', () => {
    assert.ok(luna || !process.env.CI, 'Set LUNA_CLI to the Luna executable.')
    assert.ok(hasPwsh || !process.env.CI, 'Install PowerShell 7 (pwsh).')
  })

  it(
    'tests a TypeScript project next to the other foundations',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, 'starter-repository', 'projectName=Fixture')
      install(runLuna, 'foundation-web-quality')
      install(runLuna, composite, 'tier=core')
      remove(repository, catalogCopy)
      appendFileSync(join(repository, '.gitignore'), 'dist/\n')
      assertPasses(npm(repository, 'install --no-audit --no-fund'))

      // The samples and the configuration pass the linters.
      assertPasses(script(repository, 'lint.ps1'))

      const samples = assertPasses(script(repository, 'test.ps1'))
      assert.match(samples, /Test Files +2 passed/)

      // A configuration in TypeScript can import the base with its types.
      write(
        repository,
        'vitest.config.ts',
        "import { defineConfig, mergeConfig } from 'vitest/config'\n\nimport base from './vitest.base.mjs'\n\nexport default mergeConfig(base, defineConfig({ test: {} }))\n"
      )
      write(
        repository,
        'playwright.config.ts',
        "import { createConfig } from './playwright.base.mjs'\n\nexport default createConfig({\n  build: { directory: 'dist' },\n  dev: { command: 'npm run dev', url: 'http://localhost:5173/' }\n})\n"
      )
      assertPasses(script(repository, 'lint.ps1'))
      const doubled = assertPasses(script(repository, 'test.ps1'))
      assert.match(
        doubled,
        /reads vitest\.config\.ts and ignores vitest\.config\.mjs/
      )
      remove(repository, 'vitest.config.ts')

      // A Vite configuration that Vitest does not read is named.
      write(repository, 'vite.config.js', 'export default {}\n')
      assert.match(
        assertPasses(script(repository, 'test.ps1')),
        /reads vitest\.config\.mjs and ignores vite\.config\.js/
      )
      remove(repository, 'vite.config.js')

      // Tests in TypeScript run, and pass the type check and ESLint.
      write(
        repository,
        'src/greet.ts',
        "export function greet(name: string): string {\n  return 'Hello ' + name\n}\n"
      )
      write(
        repository,
        'src/greet.test.ts',
        `import { expect, test } from 'vitest'

import { greet } from './greet'

test('greets by name', () => {
  expect(greet('Ada')).toBe('Hello Ada')
})
`
      )
      write(
        repository,
        'src/field.component.test.ts',
        `import { screen } from '@testing-library/dom'
import { expect, test } from 'vitest'

test('the field has a label', () => {
  document.body.innerHTML = '<label>Name <input /></label>'

  expect(screen.getByLabelText('Name').tagName).toBe('INPUT')
})
`
      )
      write(
        repository,
        'tests/e2e/heading.spec.ts',
        `import { expect, test } from '@playwright/test'

import { expectNoAxeViolations } from '../../eng/testing/axe.cjs'

test('the page has a heading', async ({ page }) => {
  await page.goto('./')

  await expect(page.getByRole('heading', { name: 'Sample' })).toBeVisible()
  await expectNoAxeViolations(page, { include: 'main' })
})
`
      )
      assertPasses(script(repository, 'lint.ps1'))
      assert.match(
        assertPasses(script(repository, 'test.ps1')),
        /Test Files +4 passed/
      )

      // One failing test of each kind fails the task.
      for (const file of ['src/bad.test.ts', 'src/bad.component.test.ts']) {
        write(
          repository,
          file,
          "import { expect, test } from 'vitest'\n\ntest('fails', () => {\n  expect(1).toBe(2)\n})\n"
        )
        assertFails(
          script(repository, 'test.ps1'),
          /test: 50-vitest\.ps1 failed/
        )
        remove(repository, file)
      }

      // The init task downloads the browser.
      assertPasses(script(repository, 'init.ps1', { CI: 'true' }))

      // Without a build there is nothing to test.
      assertFails(npm(repository, 'run test:e2e:core'), /Run the build first/)

      write(repository, 'dist/index.html', page('<p>Text</p>'))
      const core = assertPasses(npm(repository, 'run test:e2e:core'))
      assert.match(core, /2 passed/)
      assert.match(
        core,
        /reads playwright\.config\.ts and ignores[^.]*\.config\.mjs/
      )
      remove(repository, 'playwright.config.ts')
      assert.doesNotMatch(core, /heading\.spec/)
      assert.ok(exists(repository, 'playwright-report/index.html'))
      const all = assertPasses(npm(repository, 'run test:e2e'))
      assert.match(all, /3 passed/)

      // A subset without a test fails.
      assertFails(
        npm(repository, 'run test:e2e -- --grep @none'),
        /No tests found/
      )

      // A picture without a text alternative fails the axe check only. The
      // trace of the failed test is kept.
      write(
        repository,
        'dist/index.html',
        page('<img src="data:image/gif;base64,R0lGODlhAQABAAAAACw=" />')
      )
      const violation = npm(repository, 'run test:e2e:core')
      assertFails(violation, /image-alt/)
      assert.match(violation.output, /1 failed/)
      assert.match(violation.output, /1 passed/)
      assert.match(violation.output, /trace\.zip/)

      // A script that the build did not write fails the smoke test.
      write(
        repository,
        'dist/index.html',
        page('<script type="module" src="/assets/missing.js"></script>')
      )
      assertFails(
        npm(repository, 'run test:e2e:smoke'),
        /404 http:\/\/127\.0\.0\.1:4173\/assets\/missing\.js/
      )

      // Git sees no report.
      const files = run(repository, 'git', [
        'status',
        '--porcelain',
        '--untracked-files=all'
      ])
      assert.doesNotMatch(
        assertPasses(files),
        /playwright-report|test-results|node_modules|coverage/
      )
    }
  )

  it(
    'tests a JavaScript project alone and runs the opt-in tiers',
    { skip, timeout: 10 * minutes },
    async () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, composite)
      remove(repository, catalogCopy)
      assertPasses(npm(repository, 'install --no-audit --no-fund'))
      const packages = Object.keys(
        readJson(repository, 'package-lock.json').packages
      )
      for (const name of ['typescript', '@playwright/test']) {
        assert.ok(!packages.includes(`node_modules/${name}`), name)
      }

      const byDefault = assertPasses(script(repository, 'test.ps1'))
      assert.match(byDefault, /TEST_DATABASE_URL is not set/)
      assert.match(byDefault, /TEST_LIVE is not "true"/)
      assert.match(byDefault, /Test Files +2 passed/)

      // Asking for a tier without its setting fails and does not pass empty.
      assertFails(
        npm(repository, 'run test:database'),
        /Set TEST_DATABASE_URL to/
      )
      assertFails(npm(repository, 'run test:live'), /Set TEST_LIVE to/)

      // One server stands in for the database and for the external service.
      const port = await start(repository, [
        '--eval',
        "const s = require('http').createServer((q, r) => r.end('ok')); s.listen(0, '127.0.0.1', () => console.log(s.address().port))"
      ])
      const database = { TEST_DATABASE_URL: `postgres://127.0.0.1:${port}/x` }
      const live = {
        TEST_LIVE: 'true',
        SAMPLE_SERVICE_URL: `http://127.0.0.1:${port}/`
      }
      const everything = assertPasses(
        script(repository, 'test.ps1', { ...database, ...live })
      )
      assert.match(everything, /Test Files +4 passed/)
      assert.doesNotMatch(everything, /are skipped/)
      const alone = assertPasses(npm(repository, 'run test:database', database))
      assert.match(alone, /Test Files +1 passed/)

      // Port 1 has no database.
      assertFails(
        script(repository, 'test.ps1', {
          TEST_DATABASE_URL: 'postgres://127.0.0.1:1/x'
        }),
        /ECONNREFUSED/
      )
      // An address without a port gets the port of its scheme, and no message
      // has the password.
      const noPort = npm(repository, 'run test:database', {
        TEST_DATABASE_URL: 'postgres://user:hidden-pw@127.0.0.1/x'
      })
      assert.match(noPort.output, /5432|1 passed/)
      assert.doesNotMatch(noPort.output, /hidden-pw/)
      const unknown = npm(repository, 'run test:database', {
        TEST_DATABASE_URL: 'other://user:hidden-pw@127.0.0.1/x'
      })
      assertFails(unknown, /a host and a port/)
      assert.doesNotMatch(unknown.output, /hidden-pw/)

      // The live sample without an address fails.
      for (const result of [
        npm(repository, 'run test:live', { TEST_LIVE: 'true' }),
        script(repository, 'test.ps1', { TEST_LIVE: 'true' })
      ]) {
        assertFails(result, /Set SAMPLE_SERVICE_URL/)
      }
      for (const event of [
        { GITHUB_EVENT_NAME: 'pull_request' },
        { BUILD_REASON: 'PullRequest' }
      ]) {
        assertFails(
          script(repository, 'test.ps1', { ...live, ...event }),
          /Live tests do not run on a pull request/
        )
      }

      // The report has branches, and a file that no test loads.
      write(repository, 'src/unused.js', 'export const unused = () => 1\n')
      const coverage = assertPasses(npm(repository, 'run test:coverage'))
      assert.match(coverage, /% Branch/)
      const summary = readJson(repository, 'coverage/coverage-summary.json')
      assert.ok(
        Object.keys(summary).some((file) => file.endsWith('unused.js')),
        'The report lacks src/unused.js.'
      )

      // A component test is not lost when that pack is not installed.
      write(
        repository,
        'src/a.component.spec.js',
        "import { test } from 'vitest'\n\ntest('runs', () => {})\n"
      )
      assert.match(
        assertPasses(script(repository, 'test.ps1')),
        /Test Files +3 passed/
      )

      // A selected tier without a test file fails.
      for (const [tier, env] of [
        ['database', database],
        ['live', live]
      ]) {
        remove(repository, `tests/${tier}`)
        assertFails(
          script(repository, 'test.ps1', env),
          new RegExp(`there is no file '\\*\\.${tier}\\.test`)
        )
      }

      // A project without any test fails.
      remove(repository, 'src/a.component.spec.js')
      remove(repository, 'tests/unit')
      remove(repository, 'tests/component')
      assertFails(script(repository, 'test.ps1'), /No test files found/)
    }
  )

  it('serves the built output and nothing else', async () => {
    const folder = mkdtempSync(join(tmpdir(), 'luna-web-serve-'))
    temporaryFolders.push(folder)
    write(folder, 'secret.txt', 'secret')
    write(folder, 'build-other/secret.txt', 'secret')
    write(folder, 'build/index.html', 'start')
    write(folder, 'build/about.html', 'about')
    write(folder, 'build/docs/index.html', 'docs')
    write(folder, 'build/locked.txt', 'locked')
    const types = {
      avif: 'image/avif',
      jpeg: 'image/jpeg',
      woff: 'font/woff',
      ttf: 'font/ttf',
      xml: 'application/xml',
      map: 'application/json',
      pdf: 'application/pdf',
      mp4: 'video/mp4'
    }
    for (const extension of Object.keys(types)) {
      write(folder, `build/file.${extension}`, 'x')
    }
    const server = join(
      catalogFolder,
      'web-playwright/1.0.0/targets/eng/testing/serve-build.mjs'
    )
    const missing = run(folder, process.execPath, [server, 'none', '0'])
    assertFails(missing, /There is no .*index\.html\. Run the build first/)

    // The server prints nothing, so this wrapper reports its port.
    // It also makes one file fail at the read, as a file without rights does.
    const wrapper = `
      const fs = require('node:fs')
      const open = fs.createReadStream
      fs.createReadStream = (file) =>
        open(file.endsWith('locked.txt') ? file + '.gone' : file)
      require('node:module').syncBuiltinESMExports()
      const { Server } = require('node:net')
      const listen = Server.prototype.listen
      Server.prototype.listen = function (...args) {
        this.once('listening', () => console.log(this.address().port))
        return listen.apply(this, args)
      }
      process.argv.splice(1, 0, 'serve-build')
      import(require('node:url').pathToFileURL(${JSON.stringify(server)}))`
    const headers = new Map()
    const get = (port, path) =>
      new Promise((done, failed) => {
        // Sends the path as it is, which fetch would not do.
        request({ host: '127.0.0.1', port, path }, async (response) => {
          let body = ''
          for await (const chunk of response) {
            body += chunk
          }
          const { location } = response.headers
          headers.set(path, response.headers['content-type'])
          done(`${response.statusCode} ${location ?? body}`)
        })
          .on('error', failed)
          .end()
      })
    const port = await start(folder, ['--eval', wrapper, 'build', '0'])
    const single = await start(folder, [
      '--eval',
      wrapper,
      '--',
      'build',
      '0',
      '--single-page'
    ])
    for (const [path, expected] of [
      ['/', '200 start'],
      ['/index.html?x=1', '200 start'],
      ['/about', '200 about'],
      ['/docs/', '200 docs'],
      ['/docs', '302 /docs/'],
      ['/route', '404 Not found'],
      ['/../secret.txt', '404 Not found'],
      ['/%2e%2e%2fsecret.txt', '404 Not found'],
      ['/..%5csecret.txt', '404 Not found'],
      ['/%2e%2e%2fbuild-other/secret.txt', '404 Not found'],
      ['/%zz', '404 Not found'],
      ['/%00', '404 Not found'],
      ['/%2e%2e/secret.txt', '404 Not found'],
      ['/..\\secret.txt', '404 Not found'],
      ['/C:/Windows/win.ini', '404 Not found'],
      ['/C%3a%5cWindows%5cwin.ini', '404 Not found'],
      ['/%2f%2fserver/share', '404 Not found'],
      ['/%2fetc/passwd', '404 Not found'],
      [`/${'a'.repeat(5000)}`, '404 Not found'],
      ['/%2fdocs', '302 /docs/'],
      ['/locked.txt', '500 Error'],
      ['/', '200 start']
    ]) {
      assert.equal(await get(port, path), expected, path)
    }
    for (const [extension, type] of Object.entries(types)) {
      await get(port, `/file.${extension}`)
      assert.equal(headers.get(`/file.${extension}`), type, extension)
    }
    assert.equal(await get(single, '/route'), '200 start')
    assert.equal(await get(single, '/assets/missing.js'), '404 Not found')
  })

  it('selects the server from the environment', () => {
    // Stands in for the package, because nothing is installed here.
    const folder = mkdtempSync(join(tmpdir(), 'luna-web-config-'))
    temporaryFolders.push(folder)
    write(
      folder,
      'node_modules/@playwright/test/package.json',
      '{ "type": "module", "exports": "./index.js" }'
    )
    write(
      folder,
      'node_modules/@playwright/test/index.js',
      'export const defineConfig = (config) => config\nexport const devices = {}\n'
    )
    const targets = join(catalogFolder, 'web-playwright/1.0.0/targets')
    cpSync(
      join(targets, 'playwright.base.mjs'),
      join(folder, 'playwright.base.mjs')
    )
    write(
      folder,
      'print.mjs',
      `import { createConfig } from './playwright.base.mjs'
const own = process.argv[2] ? { command: 'preview', url: 'http://localhost:1/' } : { directory: 'out' }
const { use, webServer, grepInvert } = createConfig({ build: own, dev: { command: 'dev', url: 'http://localhost:2/' } })
console.log([use.baseURL, webServer?.command, webServer?.reuseExistingServer, grepInvert].join('|'))
`
    )
    const config = (env, ...args) =>
      run(folder, process.execPath, ['print.mjs', ...args], {
        env: { CI: '', ...env }
      })
    const serve = 'node eng/testing/serve-build.mjs "out"'
    for (const [env, args, expected] of [
      [{}, [], `http://127.0.0.1:4173/|${serve} 4173|false|`],
      [{ E2E_PORT: '5000' }, [], `http://127.0.0.1:5000/|${serve} 5000|false|`],
      [{}, ['own'], 'http://localhost:1/|preview|false|'],
      [{ E2E_SERVER: 'dev' }, [], 'http://localhost:2/|dev|true|/@smoke/'],
      [
        { E2E_SERVER: 'dev', CI: 'true' },
        [],
        'http://localhost:2/|dev|false|/@smoke/'
      ],
      [{ E2E_BASE_URL: 'https://example.com/' }, [], 'https://example.com/|||']
    ]) {
      assert.equal(assertPasses(config(env, ...args)), expected)
    }
    assertFails(config({ E2E_SERVER: 'prod' }), /must be "build" or "dev"/)
  })

  it('uses the build directory of the parameter', { skip }, () => {
    const { repository, runLuna } = createRepository()
    install(runLuna, composite, 'tier=core', 'buildDirectory=out\\web')
    assert.match(
      read(repository, 'playwright.config.mjs'),
      /directory: 'out\/web'/
    )
  })

  // Luna leaves merged JSON values. The page says what to remove by hand, and
  // this pins what it says.
  it('leaves the entries that the page says to remove', { skip }, () => {
    const { repository, runLuna } = createRepository()
    write(
      repository,
      'package.json',
      JSON.stringify({ name: 'own', scripts: { test: 'own', build: 'own' } })
    )
    install(runLuna, composite, 'tier=core')
    const { scripts } = readJson(repository, 'package.json')
    assert.equal(scripts.test, 'own')
    assert.equal(scripts.build, 'own')
    assertPasses(runLuna('uninstall', composite, ...quiet))
    for (const path of [
      'vitest.base.mjs',
      'vitest.config.mjs',
      'playwright.config.mjs',
      'tests/unit/sample.test.mjs',
      'eng/testing/axe.cjs'
    ]) {
      assert.ok(!exists(repository, path), `${path} exists.`)
    }
    const left = readJson(repository, 'package.json')
    assert.equal(left.name, 'own')
    const text = readFileSync(
      new URL(
        `../../../docs/developer/packs/reference/packs/${composite}.md`,
        import.meta.url
      ),
      'utf8'
    )
    for (const name of [
      ...Object.keys(left.scripts).filter((key) => key.startsWith('test:')),
      ...Object.keys(left.devDependencies),
      ...Object.keys(left.allowScripts)
    ]) {
      assert.ok(text.includes(`\`${name}\``), `The page lacks ${name}.`)
    }
  })
})
