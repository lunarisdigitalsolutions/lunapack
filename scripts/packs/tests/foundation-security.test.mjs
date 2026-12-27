// Installs the foundation-security composite and its packs into new Git
// repositories and runs what they install:
//
// - The secret scan finds a planted secret that is staged or in the history,
//   the allow list hides it, and the pre-commit hook stops the commit.
// - The dependency scan and the licence check pass and fail as their pages
//   say, for npm and for NuGet.
// - The three foundations install together in every order, pass the checks of
//   the documentation foundation, and let a real commit through.
// - The GitHub workflows are well formed and pin every action.
//
// The secret scan downloads Gitleaks from its GitHub release once. The npm
// and NuGet checks ask a registry that this test starts on a local port, so
// their results do not change with new advisories. Two cases install packages
// from the npm registry for the Git hooks.
//
// Set LUNA_CLI to the Luna executable. The scripts need PowerShell 7 (pwsh),
// and the NuGet cases need the .NET SDK (dotnet). Without them the tests are
// skipped locally and fail in CI.

import assert from 'node:assert/strict'
import { spawn, spawnSync } from 'node:child_process'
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
import { after, before, describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

import { loadConfig } from '../generate-catalog.mjs'
import { parseYaml } from '../lib/yaml-subset.mjs'

const composite = 'foundation-security'
const foundations = [
  'foundation-repository',
  'foundation-documentation',
  composite
]
const testFolder = dirname(fileURLToPath(import.meta.url))
const catalogFolder = loadConfig().catalogFolder
const catalogCopy = '.catalog'
const luna = process.env.LUNA_CLI ? resolve(process.env.LUNA_CLI) : null
const has = (command, args) =>
  spawnSync(command, args, { encoding: 'utf8' }).status === 0
const hasPwsh = has('pwsh', ['-NoLogo', '-NoProfile', '-Command', 'exit 0'])
// Asked outside of this repository, whose global.json pins one SDK version.
const dotnetVersion = spawnSync('dotnet', ['--version'], {
  cwd: tmpdir(),
  encoding: 'utf8'
})
const hasDotnet = dotnetVersion.status === 0
const skip = !luna
  ? 'LUNA_CLI is not set'
  : !hasPwsh
    ? 'pwsh is not installed'
    : false
const skipDotnet = skip || (!hasDotnet ? 'dotnet is not installed' : false)
const minutes = 60_000
const lifecycle = ['--scripts', 'skip', '--skip-instructions']
const contact = 'securityContact=mailto:security@example.com'

// A value that the built-in rules of Gitleaks report. It is put together here
// so that this file does not contain it, and it opens nothing.
const fakeSecret = ['ghp_', 'x7Kq2mVb9TzR4wLs8N', 'dY3hJf6GcP1aEu5oXi'].join('')
const fakeSecretFile = `token = "${fakeSecret}"\n`

const temporaryFolders = []
let registry = null
after(() => {
  registry?.process.kill()
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true, maxRetries: 5 })
  }
})

function temporaryFolder(name) {
  const folder = mkdtempSync(join(tmpdir(), `luna-security-${name}-`))
  temporaryFolders.push(folder)
  return folder
}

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

function initializeGit(repository) {
  git(repository, 'init', '--quiet', '--initial-branch', 'main')
  git(repository, 'config', 'user.name', 'Fixture')
  git(repository, 'config', 'user.email', 'fixture@example.com')
  git(repository, 'config', 'commit.gpgsign', 'false')
  git(repository, 'config', 'core.autocrlf', 'false')
}

// A new Git repository with a Luna project and the catalog as its source.
function createRepository() {
  const root = temporaryFolder('repository')
  const repository = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(repository)
  mkdirSync(profile)
  initializeGit(repository)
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
  return result
}

function uninstall(runLuna, pack) {
  const result = runLuna('uninstall', pack, ...lifecycle)
  assert.equal(result.exitCode, 0, `Uninstalling ${pack}:\n${result.output}`)
}

function removeCatalog(repository) {
  rmSync(join(repository, catalogCopy), { recursive: true, force: true })
}

function installPackages(repository) {
  // On Windows, npm is a command file that only a shell can start.
  runOrFail(repository, 'npm install --no-audit --no-fund', [], {
    shell: true
  })
}

function script(repository, name, args = [], options = {}) {
  return run(
    repository,
    'pwsh',
    [
      '-NoLogo',
      '-NoProfile',
      '-File',
      join(
        repository,
        name.endsWith('.ps1') ? name : `eng/security/${name}.ps1`
      ),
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

const read = (repository, path) => readFileSync(join(repository, path), 'utf8')

function listFiles(repository, folder = '') {
  const ignored = new Set([
    '.git',
    '.tools',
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

// Gitleaks is downloaded once, by the script of the pack, and then copied
// into each repository. A download that fails stops every test that needs it.
let gitleaksFolder = null
function seedGitleaks(repository) {
  if (!gitleaksFolder) {
    const scratch = temporaryFolder('gitleaks')
    initializeGit(scratch)
    cpSync(
      join(
        catalogFolder,
        'security-secret-scanning-gitleaks/2.0.0/targets/eng'
      ),
      join(scratch, 'eng'),
      { recursive: true }
    )
    const result = script(scratch, 'secret-scan', ['-Scope', 'staged'])
    assert.equal(
      result.exitCode,
      0,
      `Gitleaks could not be obtained:\n${result.output}`
    )
    assert.match(
      result.output,
      /downloading version \d+\.\d+\.\d+ from https:\/\/github\.com\/gitleaks\/gitleaks\/releases\/download\//
    )
    gitleaksFolder = join(scratch, '.tools')
    assert.ok(existsSync(gitleaksFolder), 'The script left no program.')
  }
  cpSync(gitleaksFolder, join(repository, '.tools'), { recursive: true })
}

// Starts the registry of fixtures/security/fake-registry.mjs once.
async function startRegistry() {
  if (!registry) {
    const child = spawn(
      process.execPath,
      [join(testFolder, 'fixtures/security/fake-registry.mjs')],
      { stdio: ['ignore', 'pipe', 'inherit'] }
    )
    const port = await new Promise((resolvePort, reject) => {
      child.once('error', reject)
      child.once('exit', () => reject(new Error('The registry stopped.')))
      child.stdout.once('data', (data) =>
        resolvePort(JSON.parse(String(data)).port)
      )
    })
    registry = { process: child, port }
  }
  return registry.port
}

// A package.json and a lock file that name packages and their licences. The
// scan and the check read the lock file, so no package is installed.
function writeNpmProject(repository, packages) {
  const dependencies = Object.fromEntries(
    Object.keys(packages).map((name) => [name, '1.0.0'])
  )
  const root = { name: 'fixture', version: '1.0.0', dependencies }
  const locked = { '': root }
  for (const [name, license] of Object.entries(packages)) {
    locked[`node_modules/${name}`] = {
      version: '1.0.0',
      resolved: `http://127.0.0.1/${name}-1.0.0.tgz`,
      integrity: 'sha512-AAAA',
      ...(license ? { license } : {})
    }
  }
  write(repository, 'package.json', `${JSON.stringify(root, null, 2)}\n`)
  write(
    repository,
    'package-lock.json',
    `${JSON.stringify({ ...root, lockfileVersion: 3, requires: true, packages: locked }, null, 2)}\n`
  )
}

// A project that references packages of the local registry. It targets the
// framework of the installed SDK, so that the restore needs nothing else.
function writeDotnetProject(repository, port, packages, settings = {}) {
  const framework = `net${dotnetVersion.stdout.trim().split('.')[0]}.0`
  const references = packages
    .map((id) => `    <PackageReference Include="${id}" Version="1.0.0" />`)
    .join('\n')
  write(
    repository,
    'src/App/App.csproj',
    `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>${framework}</TargetFramework>${settings.properties ?? ''}
  </PropertyGroup>
  <ItemGroup>
${references}${settings.items ?? ''}
  </ItemGroup>
</Project>
`
  )
  write(
    repository,
    'nuget.config',
    `<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="fixture" value="http://127.0.0.1:${port}/nuget/v3/index.json" allowInsecureConnections="true" />
  </packageSources>
  <packageSourceMapping>
    <clear />
  </packageSourceMapping>
</configuration>
`
  )
}

// A port on which nothing answers.
const closedPort = 9

describe('requirements', () => {
  it('has the Luna CLI, PowerShell and the .NET SDK in CI', () => {
    assert.ok(luna || !process.env.CI, 'Set LUNA_CLI to the Luna executable.')
    assert.ok(hasPwsh || !process.env.CI, 'Install PowerShell 7 (pwsh).')
    assert.ok(hasDotnet || !process.env.CI, 'Install the .NET SDK (dotnet).')
    // CI names a pinned actionlint. A path that does not start must not turn
    // the workflow check off without a word.
    assert.ok(
      !process.env.ACTIONLINT || has(process.env.ACTIONLINT, ['-version']),
      'ACTIONLINT is set, and that program does not start.'
    )
  })
})

describe(`${composite} alone in a repository without a package.json`, () => {
  it(
    'stops a commit with a planted secret, finds it in the history, and honors the allow list',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      // The documented command for the default tier asks for nothing.
      install(runLuna, composite)
      removeCatalog(repository)
      assert.deepEqual(
        Object.keys(JSON.parse(read(repository, 'package.json'))),
        ['scripts', 'devDependencies']
      )
      assert.deepEqual(
        Object.keys(
          JSON.parse(read(repository, 'package.json')).devDependencies
        ),
        ['husky']
      )
      seedGitleaks(repository)
      installPackages(repository)

      // What the packs installed has no finding, and the commit passes
      // through the hook.
      git(repository, 'add', '--all')
      const staged = git(repository, 'diff', '--cached', '--name-only')
      assert.doesNotMatch(staged, /node_modules\/|\.tools\//)
      const first = run(repository, 'git', [
        'commit',
        '--message',
        'Add security checks'
      ])
      assert.equal(first.exitCode, 0, first.output)
      assert.match(first.output, /no leaks found/)
      assert.equal(script(repository, 'secret-scan').exitCode, 0)

      // A staged secret stops the commit. The report names the file and
      // does not print the secret.
      write(repository, 'config/settings.ini', fakeSecretFile)
      git(repository, 'add', 'config/settings.ini')
      const stopped = run(repository, 'git', [
        'commit',
        '--message',
        'Add settings'
      ])
      assert.notEqual(
        stopped.exitCode,
        0,
        `The commit passed:\n${stopped.output}`
      )
      assert.match(stopped.output, /leaks found: 1/)
      assert.match(stopped.output, /config\/settings\.ini/)
      assert.match(stopped.output, /secret-scan: the scan found a secret/)
      assert.ok(!stopped.output.includes(fakeSecret), 'The secret was printed.')
      assert.equal(git(repository, 'log', '--oneline').split('\n').length, 1)

      // The history scan does not look at what is only staged.
      assert.equal(script(repository, 'secret-scan').exitCode, 0)

      // A secret that reached the history is found there, also after a
      // later commit removed it.
      git(
        repository,
        'commit',
        '--quiet',
        '--no-verify',
        '--message',
        'Add settings'
      )
      write(repository, 'config/settings.ini', 'token = ""\n')
      git(repository, 'add', 'config/settings.ini')
      git(repository, 'commit', '--quiet', '--message', 'Remove the token')
      const history = script(repository, 'secret-scan')
      assert.equal(history.exitCode, 1, history.output)
      assert.match(history.output, /config\/settings\.ini/)
      assert.equal(
        script(repository, 'secret-scan', ['-Scope', 'staged']).exitCode,
        0
      )

      // An entry in the allow list of the project hides the value.
      appendFileSync(
        join(repository, '.gitleaks.toml'),
        `\n[[allowlists]]\ndescription = "A token of the test. It opens nothing."\nregexes = ['''^${fakeSecret.slice(0, 12)}''']\n`
      )
      const allowed = script(repository, 'secret-scan')
      assert.equal(allowed.exitCode, 0, allowed.output)
    }
  )

  it('does not scan outside a Git repository and says why', { skip }, () => {
    const folder = temporaryFolder('no-git')
    cpSync(
      join(
        catalogFolder,
        'security-secret-scanning-gitleaks/2.0.0/targets/eng'
      ),
      join(folder, 'eng'),
      { recursive: true }
    )
    const result = script(folder, 'secret-scan', [], {
      env: { GIT_CEILING_DIRECTORIES: dirname(folder) }
    })
    assert.equal(result.exitCode, 2, result.output)
    assert.match(result.output, /secret-scan: the scan needs a Git repository/)
  })

  it(
    'does not use a download whose checksum differs',
    { skip, timeout: 5 * minutes },
    () => {
      const folder = temporaryFolder('checksum')
      initializeGit(folder)
      const source = readFileSync(
        join(
          catalogFolder,
          'security-secret-scanning-gitleaks/2.0.0/targets/eng/security/secret-scan.ps1'
        ),
        'utf8'
      )
      // Every pinned checksum gets another first character.
      const changed = source.replace(
        /= '([0-9a-f])([0-9a-f]{63})'/g,
        (_, first, rest) => `= '${first === '0' ? '1' : '0'}${rest}'`
      )
      assert.notEqual(changed, source)
      write(folder, 'eng/security/secret-scan.ps1', changed)
      const result = script(folder, 'secret-scan')
      assert.equal(result.exitCode, 2, result.output)
      assert.match(
        result.output,
        /the SHA-256 checksum of gitleaks_.+ is [0-9a-f]{64}, and the pinned checksum is [0-9a-f]{64}\. The file was not used\./
      )
      assert.deepEqual(readdirSync(join(folder, '.tools/gitleaks')), [])
    }
  )

  it(
    'reports a configuration that Gitleaks cannot read, a damaged program, and --exit-code as errors',
    { skip, timeout: 5 * minutes },
    () => {
      const folder = temporaryFolder('errors')
      initializeGit(folder)
      cpSync(
        join(
          catalogFolder,
          'security-secret-scanning-gitleaks/2.0.0/targets/eng'
        ),
        join(folder, 'eng'),
        { recursive: true }
      )
      seedGitleaks(folder)
      write(folder, 'config/settings.ini', fakeSecretFile)
      git(folder, 'add', '--all')
      git(folder, 'commit', '--quiet', '--message', 'Add settings')
      const finding = script(folder, 'secret-scan')
      assert.equal(finding.exitCode, 1, finding.output)

      // An argument must not turn the finding into a success.
      for (const args of [['--exit-code', '0'], ['--exit-code=0']]) {
        const overridden = script(folder, 'secret-scan', args)
        assert.equal(overridden.exitCode, 2, overridden.output)
        assert.match(overridden.output, /secret-scan: do not pass --exit-code/)
      }

      // A configuration with a syntax error is an error, also while the
      // history has a secret.
      write(folder, '.gitleaks.toml', 'this is [not valid TOML\n')
      const broken = script(folder, 'secret-scan')
      assert.equal(broken.exitCode, 2, broken.output)
      assert.match(broken.output, /unable to load gitleaks config/)
      assert.match(
        broken.output,
        /secret-scan: the scan could not run\. Gitleaks ended with exit code 1, which is an error and not a finding/
      )
      assert.doesNotMatch(broken.output, /the scan found a secret/)
      rmSync(join(folder, '.gitleaks.toml'))

      // A program file that is empty, or that is not a program, cannot be
      // started.
      const version = readdirSync(join(folder, '.tools/gitleaks'))[0]
      const program = readdirSync(join(folder, '.tools/gitleaks', version))[0]
      for (const content of ['', 'This is not a program.\n']) {
        writeFileSync(
          join(folder, '.tools/gitleaks', version, program),
          content
        )
        const damaged = script(folder, 'secret-scan')
        assert.equal(damaged.exitCode, 2, damaged.output)
        assert.match(
          damaged.output,
          /secret-scan: the scan could not run\. The Gitleaks program in \.tools\/gitleaks could not be started: \S/
        )
        assert.match(
          damaged.output,
          /secret-scan: delete the folder \.tools\/gitleaks and run the scan again\./
        )
        assert.doesNotMatch(damaged.output, /the scan found a secret/)
      }
    }
  )

  it('stops the commit when PowerShell is missing', { skip }, () => {
    const hook = join(
      catalogFolder,
      'husky-gitleaks/1.0.0/targets/.husky/pre-commit.d/20-gitleaks.sh'
    )
    let shell = '/bin/sh'
    if (process.platform === 'win32') {
      // Git for Windows brings the shell that runs the hooks.
      const gitPath = spawnSync('where', ['git'], {
        encoding: 'utf8'
      }).stdout.split(/\r?\n/)[0]
      shell = join(dirname(dirname(gitPath)), 'bin', 'sh.exe')
    }
    assert.ok(existsSync(shell), `${shell} is missing.`)
    // The shell is started by its full path and finds no program at all.
    const empty = temporaryFolder('no-pwsh')
    const result = run(empty, shell, [hook], {
      env: { PATH: empty, Path: empty }
    })
    assert.equal(result.exitCode, 1, result.output)
    assert.match(
      result.output,
      /^secret-scan: the secret scan needs PowerShell 7 \(pwsh\), and it is not installed\. Install it from \S+ and commit again\.$/
    )
  })
})

describe('security-dependency-scan', () => {
  let repository
  let port
  let environment
  before(async () => {
    if (skip) {
      return
    }
    port = await startRegistry()
    const created = createRepository()
    repository = created.repository
    install(created.runLuna, 'security-dependency-scan')
    removeCatalog(repository)
    const cache = temporaryFolder('nuget')
    environment = {
      npm_config_registry: `http://127.0.0.1:${port}/`,
      npm_config_fetch_retries: '0',
      NUGET_PACKAGES: join(cache, 'packages'),
      NUGET_HTTP_CACHE_PATH: join(cache, 'http'),
      // A feed that does not answer is asked once.
      NUGET_ENHANCED_MAX_NETWORK_TRY_COUNT: '1',
      DOTNET_NOLOGO: '1',
      DOTNET_CLI_TELEMETRY_OPTOUT: '1'
    }
  })
  const scan = (options = {}) =>
    script(repository, 'dependency-scan', [], {
      env: { ...environment, ...options }
    })
  const exceptions = (entries) =>
    write(
      repository,
      'eng/security/dependency-scan-exceptions.json',
      `${JSON.stringify({ exceptions: entries }, null, 2)}\n`
    )

  it('succeeds and says so when there is nothing to scan', { skip }, () => {
    const result = scan()
    assert.equal(result.exitCode, 0, result.output)
    assert.match(result.output, /dependency-scan: nothing to scan\./)
  })

  it('handles npm findings by severity', { skip, timeout: 5 * minutes }, () => {
    // High blocks, and the lower finding is listed with it.
    writeNpmProject(repository, {
      'fixture-high': 'MIT',
      'fixture-moderate': 'MIT'
    })
    const high = scan()
    assert.equal(high.exitCode, 1, high.output)
    assert.match(
      high.output,
      /high: fixture-high .+GHSA-aaaa-bbbb-cccc \[blocks\]/
    )
    assert.match(high.output, /moderate: fixture-moderate .+\[reported\]/)
    assert.match(high.output, /1 finding\(s\) of severity high or critical/)

    // An exception with a reason and a date accepts the advisory. One that
    // matches no finding is reported.
    exceptions([
      {
        advisory: 'ghsa-aaaa-bbbb-cccc',
        reason: 'Not reachable.',
        expires: '2999-12-31'
      },
      {
        advisory: 'GHSA-zzzz-zzzz-zzzz',
        reason: 'Fixed long ago.',
        expires: '2999-12-31'
      }
    ])
    const accepted = scan()
    assert.equal(accepted.exitCode, 0, accepted.output)
    assert.match(accepted.output, /\[accepted: Not reachable\.\]/)
    assert.match(
      accepted.output,
      /warning: the exception for GHSA-zzzz-zzzz-zzzz matched no finding/
    )
    assert.doesNotMatch(accepted.output, /GHSA-aaaa-bbbb-cccc matched no/i)

    // After its date, the finding blocks again.
    exceptions([
      {
        advisory: 'GHSA-aaaa-bbbb-cccc',
        reason: 'Not reachable.',
        expires: '2020-01-31'
      }
    ])
    const expired = scan()
    assert.equal(expired.exitCode, 1, expired.output)
    assert.match(expired.output, /expired on 2020-01-31 and is not used/)
    assert.match(expired.output, /GHSA-aaaa-bbbb-cccc \[blocks\]/)

    // An entry that is not complete, or that the scan could never match,
    // is an error and not a pass.
    for (const [entry, message] of [
      [
        { advisory: 'GHSA-aaaa-bbbb-cccc', expires: '2999-12-31' },
        /needs an "advisory", a "reason" and an "expires" date/
      ],
      [
        { advisory: 'GHSA-aaaa-bbbb-cccc', reason: 'Not reachable.' },
        /the exception for GHSA-aaaa-bbbb-cccc has no "expires" date/
      ],
      [
        {
          advisory: 'GHSA-aaaa-bbbb-cccc',
          reason: 'Not reachable.',
          expires: '31.12.2999'
        },
        /has the date '31\.12\.2999' in "expires"\. Write it as YYYY-MM-DD/
      ],
      [
        {
          advisory: 'CVE-2024-0001',
          reason: 'Not reachable.',
          expires: '2999-12-31'
        },
        /the exception for 'CVE-2024-0001' does not name an advisory that the scan can match/
      ]
    ]) {
      exceptions([entry])
      const refused = scan()
      assert.equal(refused.exitCode, 2, refused.output)
      assert.match(refused.output, message)
    }
    exceptions([])

    // Only moderate: the scan passes and reports the finding.
    writeNpmProject(repository, {
      'fixture-moderate': 'MIT',
      'fixture-clean': 'MIT'
    })
    const moderate = scan()
    assert.equal(moderate.exitCode, 0, moderate.output)
    assert.match(moderate.output, /moderate: fixture-moderate .+\[reported\]/)
    assert.match(moderate.output, /1 finding\(s\) of lower severity/)

    // A registry that does not answer is an error and not a pass.
    const unreachable = scan({
      npm_config_registry: `http://127.0.0.1:${closedPort}/`
    })
    assert.equal(unreachable.exitCode, 2, unreachable.output)
    assert.match(
      unreachable.output,
      /'npm audit' got no answer from the registry for package-lock\.json \(exit code \d+\): .*(ECONNREFUSED|127\.0\.0\.1)/
    )
    assert.match(unreachable.output, /the result is not complete/)

    rmSync(join(repository, 'package.json'))
    rmSync(join(repository, 'package-lock.json'))
  })

  it(
    'does not pass a package.json whose dependencies no npm lock file covers',
    { skip },
    () => {
      const manifest = (content) =>
        write(repository, 'package.json', `${JSON.stringify(content)}\n`)

      // Without dependencies there is nothing to scan.
      manifest({ name: 'fixture', scripts: { build: 'true' } })
      const empty = scan()
      assert.equal(empty.exitCode, 0, empty.output)
      assert.match(empty.output, /dependency-scan: nothing to scan\./)

      manifest({
        name: 'fixture',
        devDependencies: { 'fixture-high': '1.0.0' }
      })
      const unlocked = scan()
      assert.equal(unlocked.exitCode, 2, unlocked.output)
      assert.match(
        unlocked.output,
        /dependency-scan: package\.json lists dependencies, and there is no package-lock\.json next to it\./
      )

      for (const lock of ['pnpm-lock.yaml', 'yarn.lock']) {
        write(repository, lock, '')
        const other = scan()
        assert.equal(other.exitCode, 2, other.output)
        assert.match(
          other.output,
          new RegExp(
            `package\\.json lists dependencies, and ${lock.replace('.', '\\.')} locks them\\. That package manager is not supported`
          )
        )
        rmSync(join(repository, lock))
      }

      // A workspace is covered by the lock file of the folder above it, and
      // another folder with a package.json is not.
      writeNpmProject(repository, { 'fixture-clean': 'MIT' })
      const lockPath = join(repository, 'package-lock.json')
      const lock = JSON.parse(readFileSync(lockPath, 'utf8'))
      lock.packages['packages/member'] = {
        version: '1.0.0',
        dependencies: { 'fixture-clean': '1.0.0' }
      }
      writeFileSync(lockPath, `${JSON.stringify(lock, null, 2)}\n`)
      const member = {
        name: 'member',
        dependencies: { 'fixture-clean': '1.0.0' }
      }
      write(repository, 'packages/member/package.json', JSON.stringify(member))
      const workspace = scan()
      assert.equal(workspace.exitCode, 0, workspace.output)
      write(repository, 'tools/other/package.json', JSON.stringify(member))
      const other = scan()
      assert.equal(other.exitCode, 2, other.output)
      assert.match(
        other.output,
        /dependency-scan: tools\/other\/package\.json lists dependencies, and there is no package-lock\.json next to it\./
      )

      for (const path of [
        'package.json',
        'package-lock.json',
        'packages',
        'tools'
      ]) {
        rmSync(join(repository, path), { recursive: true })
      }
    }
  )

  it(
    'handles NuGet findings by severity',
    { skip: skipDotnet, timeout: 10 * minutes },
    () => {
      writeDotnetProject(repository, port, ['Fixture.High', 'Fixture.Moderate'])
      const high = scan()
      assert.equal(high.exitCode, 1, high.output)
      assert.match(
        high.output,
        /high: Fixture\.High 1\.0\.0 in NuGet \(src\/App\/App\.csproj\)\. \S+GHSA-gggg-hhhh-jjjj \[blocks\]/
      )
      assert.match(
        high.output,
        /moderate: Fixture\.Moderate 1\.0\.0 .+\[reported\]/
      )

      // Settings that hide the audit warnings of a restore hide nothing
      // here, and a project that treats warnings as errors is still scanned.
      writeDotnetProject(
        repository,
        port,
        ['Fixture.High', 'Fixture.Moderate'],
        {
          properties: `
    <NoWarn>NU1902;NU1903</NoWarn>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>`,
          items: `
    <NuGetAuditSuppress Include="https://github.com/advisories/GHSA-gggg-hhhh-jjjj" />`
        }
      )
      const hidden = scan()
      assert.equal(hidden.exitCode, 1, hidden.output)
      assert.match(
        hidden.output,
        /high: Fixture\.High 1\.0\.0 in NuGet \(src\/App\/App\.csproj\)\. \S+GHSA-gggg-hhhh-jjjj \[blocks\]/
      )

      // Only the exceptions file accepts the advisory.
      exceptions([
        {
          advisory: 'GHSA-gggg-hhhh-jjjj',
          reason: 'Not reachable.',
          expires: '2999-12-31'
        }
      ])
      const accepted = scan()
      assert.equal(accepted.exitCode, 0, accepted.output)
      assert.match(accepted.output, /Fixture\.High 1\.0\.0 .+\[accepted: /)
      exceptions([])

      writeDotnetProject(repository, port, ['Fixture.Moderate'])
      const moderate = scan()
      assert.equal(moderate.exitCode, 0, moderate.output)
      assert.match(
        moderate.output,
        /moderate: Fixture\.Moderate 1\.0\.0 .+\[reported\]/
      )

      // The package is in the local cache now. A feed that does not answer
      // must still not count as "no finding".
      writeDotnetProject(repository, closedPort, ['Fixture.Moderate'])
      const unreachable = scan()
      assert.equal(unreachable.exitCode, 2, unreachable.output)
      assert.match(
        unreachable.output,
        /dependency-scan: (NuGet could not get the advisories|'dotnet restore' failed) for src\/App\/App\.csproj/
      )
      assert.match(unreachable.output, /the result is not complete/)
    }
  )
})

describe('security-license-check', () => {
  let repository
  let port
  let environment
  before(async () => {
    if (skip) {
      return
    }
    port = await startRegistry()
    const created = createRepository()
    repository = created.repository
    install(created.runLuna, 'security-license-check')
    removeCatalog(repository)
    const cache = temporaryFolder('nuget')
    environment = {
      NUGET_PACKAGES: join(cache, 'packages'),
      NUGET_HTTP_CACHE_PATH: join(cache, 'http'),
      DOTNET_NOLOGO: '1',
      DOTNET_CLI_TELEMETRY_OPTOUT: '1'
    }
  })
  const check = () =>
    script(repository, 'license-check', [], { env: environment })
  const policyPath = 'eng/security/license-policy.json'
  const setPolicy = (change) => {
    const policy = JSON.parse(read(repository, policyPath))
    change(policy)
    write(repository, policyPath, `${JSON.stringify(policy, null, 2)}\n`)
  }

  it('succeeds and says so when there is nothing to check', { skip }, () => {
    const result = check()
    assert.equal(result.exitCode, 0, result.output)
    assert.match(result.output, /license-check: nothing to check\./)
  })

  it('checks npm licences against the policy', { skip }, () => {
    // Every licence is on the default list, alone or as one side of "OR".
    writeNpmProject(repository, {
      'fixture-mit': 'MIT',
      'fixture-choice': '(GPL-3.0-only OR Apache-2.0)',
      'fixture-both': 'MIT AND BSD-3-Clause'
    })
    const allowed = check()
    assert.equal(allowed.exitCode, 0, allowed.output)
    assert.match(allowed.output, /3 package\(s\) checked/)

    // A licence that is not on the list fails, and so do a package that
    // states none and an expression that needs a licence that is not allowed.
    writeNpmProject(repository, {
      'fixture-mit': 'MIT',
      'fixture-copyleft': 'GPL-3.0-only',
      'fixture-both': 'MIT AND GPL-3.0-only',
      'fixture-silent': ''
    })
    const refused = check()
    assert.equal(refused.exitCode, 1, refused.output)
    assert.match(
      refused.output,
      /not allowed: fixture-copyleft 1\.0\.0 \(npm, package-lock\.json\) has the licence 'GPL-3\.0-only'\./
    )
    assert.match(
      refused.output,
      /not allowed: fixture-both 1\.0\.0 .+'MIT AND GPL-3\.0-only'/
    )
    assert.match(
      refused.output,
      /not allowed: fixture-silent 1\.0\.0 .+states no licence/
    )
    assert.doesNotMatch(refused.output, /fixture-mit/)
    assert.match(refused.output, /3 package\(s\) have a licence/)

    // An exception needs a reason.
    setPolicy((policy) => {
      policy.exceptions = [{ package: 'fixture-copyleft' }]
    })
    const noReason = check()
    assert.equal(noReason.exitCode, 2, noReason.output)
    assert.match(noReason.output, /needs a "package" and a "reason"/)

    // Exceptions with a reason, and a licence added to the list.
    setPolicy((policy) => {
      policy.allowed.push('GPL-3.0-only')
      policy.exceptions = [
        { package: 'fixture-silent', reason: 'MIT, see its repository.' },
        { package: 'fixture-mit', version: '9.9.9', reason: 'Not used.' }
      ]
    })
    const excepted = check()
    assert.equal(excepted.exitCode, 0, excepted.output)
    assert.match(
      excepted.output,
      /exception: fixture-silent 1\.0\.0 .+Reason: MIT, see its repository\./
    )

    // An exception for another version does not apply.
    setPolicy((policy) => {
      policy.allowed = policy.allowed.filter((id) => id !== 'GPL-3.0-only')
      policy.exceptions = [
        { package: 'fixture-silent', reason: 'MIT, see its repository.' },
        { package: 'fixture-both', reason: 'Build tool only.' },
        { package: 'fixture-copyleft', version: '2.0.0', reason: 'Wrong.' }
      ]
    })
    const otherVersion = check()
    assert.equal(otherVersion.exitCode, 1, otherVersion.output)
    assert.match(otherVersion.output, /not allowed: fixture-copyleft 1\.0\.0/)
    assert.match(otherVersion.output, /1 package\(s\) have a licence/)

    rmSync(join(repository, 'package.json'))
    rmSync(join(repository, 'package-lock.json'))
    setPolicy((policy) => {
      policy.exceptions = []
    })
  })

  it(
    'does not pass a package.json whose dependencies no npm lock file covers',
    { skip },
    () => {
      const manifest = {
        name: 'fixture',
        dependencies: { 'fixture-mit': '1.0.0' }
      }
      write(repository, 'package.json', `${JSON.stringify(manifest)}\n`)
      const unlocked = check()
      assert.equal(unlocked.exitCode, 2, unlocked.output)
      assert.match(
        unlocked.output,
        /license-check: package\.json lists dependencies, and there is no package-lock\.json next to it\./
      )
      write(repository, 'pnpm-lock.yaml', '')
      const other = check()
      assert.equal(other.exitCode, 2, other.output)
      assert.match(
        other.output,
        /pnpm-lock\.yaml locks them\. That package manager is not supported/
      )
      rmSync(join(repository, 'pnpm-lock.yaml'))

      // A lock file in the format of npm 6 has no licences.
      const old = {
        name: 'fixture',
        version: '1.0.0',
        lockfileVersion: 1,
        requires: true,
        dependencies: { 'fixture-mit': { version: '1.0.0' } }
      }
      write(repository, 'package-lock.json', `${JSON.stringify(old)}\n`)
      const versionOne = check()
      assert.equal(versionOne.exitCode, 2, versionOne.output)
      assert.match(
        versionOne.output,
        /package-lock\.json has no "packages" list\. Write it again with npm 7 or later\./
      )

      rmSync(join(repository, 'package.json'))
      rmSync(join(repository, 'package-lock.json'))
    }
  )

  it(
    'reads a lock file that npm wrote, with a package that states its licence in an older form',
    { skip, timeout: 5 * minutes },
    () => {
      // json-schema 0.2.3 has a "licenses" list and no "license" value, so
      // npm writes no licence for it into the lock file. Both packages have
      // no dependencies.
      const manifest = {
        name: 'fixture',
        version: '1.0.0',
        dependencies: { isarray: '2.0.5', 'json-schema': '0.2.3' }
      }
      write(repository, 'package.json', `${JSON.stringify(manifest)}\n`)
      const npm = (args) =>
        runOrFail(repository, `npm install ${args} --no-audit --no-fund`, [], {
          shell: true
        })
      npm('--package-lock-only')
      const locked = JSON.parse(read(repository, 'package-lock.json')).packages
      assert.equal(locked['node_modules/isarray'].license, 'MIT')
      assert.equal(locked['node_modules/json-schema'].license, undefined)

      // Without the installed package, the licence is unknown, and the check
      // says how to find out.
      const unknown = check()
      assert.equal(unknown.exitCode, 1, unknown.output)
      assert.match(
        unknown.output,
        /not allowed: json-schema 0\.2\.3 \(npm, package-lock\.json\) states no licence in the lock file, and the package is not installed/
      )
      assert.doesNotMatch(unknown.output, /isarray/)

      // With the installed package, the check reads both licences.
      npm('--ignore-scripts')
      const read2 = check()
      assert.equal(read2.exitCode, 1, read2.output)
      assert.match(
        read2.output,
        /not allowed: json-schema 0\.2\.3 \(npm, package-lock\.json\) has the licence '\(AFLv2\.1 OR BSD\)'\./
      )

      setPolicy((policy) => {
        policy.exceptions = [
          {
            package: 'json-schema',
            version: '0.2.3',
            reason: 'BSD, see its file.'
          }
        ]
      })
      const excepted = check()
      assert.equal(excepted.exitCode, 0, excepted.output)
      assert.match(excepted.output, /2 package\(s\) checked/)

      for (const path of [
        'package.json',
        'package-lock.json',
        'node_modules'
      ]) {
        rmSync(join(repository, path), { recursive: true })
      }
      setPolicy((policy) => {
        policy.exceptions = []
      })
    }
  )

  it(
    'checks NuGet licences against the policy',
    { skip: skipDotnet, timeout: 10 * minutes },
    () => {
      writeDotnetProject(repository, port, ['Fixture.Permissive'])
      const allowed = check()
      assert.equal(allowed.exitCode, 0, allowed.output)
      assert.match(allowed.output, /1 package\(s\) in src\/App\/App\.csproj/)

      writeDotnetProject(repository, port, [
        'Fixture.Permissive',
        'Fixture.Copyleft'
      ])
      const refused = check()
      assert.equal(refused.exitCode, 1, refused.output)
      assert.match(
        refused.output,
        /not allowed: Fixture\.Copyleft 1\.0\.0 \(NuGet, src\/App\/App\.csproj\) has the licence 'GPL-3\.0-only'\./
      )
      assert.doesNotMatch(refused.output, /Fixture\.Permissive/)

      setPolicy((policy) => {
        policy.exceptions = [
          { package: 'Fixture.Copyleft', reason: 'Test tool, not shipped.' }
        ]
      })
      const excepted = check()
      assert.equal(excepted.exitCode, 0, excepted.output)
      assert.match(
        excepted.output,
        /exception: Fixture\.Copyleft 1\.0\.0 .+Reason: Test tool, not shipped\./
      )
    }
  )
})

describe('the three foundations together', () => {
  const orders = [
    [0, 1, 2],
    [0, 2, 1],
    [1, 0, 2],
    [1, 2, 0],
    [2, 0, 1],
    [2, 1, 0]
  ].map((order) => order.map((index) => foundations[index]))

  // The first install names the project, because every foundation brings the
  // README pack. The security foundation takes the contact.
  function installAll(runLuna, order, securityParameters = []) {
    let named = false
    for (const pack of order) {
      const parameters = ['tier=core']
      if (pack === composite) {
        parameters.push(contact, ...securityParameters)
      }
      if (!named) {
        parameters.push('projectName=Fixture')
        named = true
      }
      install(runLuna, pack, ...parameters)
    }
  }

  for (const order of orders) {
    it(`install and uninstall: ${order.join(', then ')}`, { skip }, () => {
      const { repository, runLuna } = createRepository()
      const before = listFiles(repository)
      installAll(runLuna, order)
      const installed = listFiles(repository)
      const readFile = (path) => read(repository, path)

      for (const marker of [
        'Lunapack repository overview',
        'Lunapack repository tasks',
        'Lunapack documentation pointer',
        'Lunapack security checks'
      ]) {
        assert.match(readFile('README.md'), new RegExp(`BEGIN ${marker}`))
      }
      for (const marker of [
        'Lunapack Node.js package ignores',
        'Lunapack documentation tool ignores',
        'Lunapack security tool ignores',
        'Lunapack downloaded tool ignores'
      ]) {
        assert.match(readFile('.gitignore'), new RegExp(`BEGIN ${marker}`))
      }
      assert.deepEqual(readdirSync(join(repository, '.husky/pre-commit.d')), [
        '20-gitleaks.sh',
        '50-lint-staged.sh'
      ])
      for (const path of [
        'eng/tasks/Invoke-Task.ps1',
        'eng/security/secret-scan.ps1',
        'eng/security/dependency-scan.ps1',
        'eng/security/license-check.ps1',
        'SECURITY.md',
        '.gitleaks.toml'
      ]) {
        assert.ok(installed.includes(path), `${path} is missing.`)
      }
      const manifest = JSON.parse(readFile('package.json'))
      assert.equal(manifest.scripts.prepare, 'husky')
      for (const name of [
        'husky',
        'lint-staged',
        'cspell',
        '@commitlint/cli'
      ]) {
        assert.ok(manifest.devDependencies?.[name], `${name} is missing.`)
      }

      // Each uninstall keeps what another foundation still needs.
      uninstall(runLuna, order[0])
      assert.ok(
        existsSync(join(repository, '.husky/pre-commit')),
        'The hook is gone while a foundation still uses it.'
      )
      uninstall(runLuna, order[1])
      uninstall(runLuna, order[2])
      assert.match(readFile('lunapack.yml'), /^packs: \[\]$/m)

      // Luna keeps files that received JSON, and files that only had marked
      // sections stay as empty files. Everything else is gone.
      const merged = new Set(['package.json', 'cspell.json', '.remarkrc.json'])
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
    })
  }

  it(
    'pass the documentation checks and commit through both hooks',
    { skip, timeout: 15 * minutes },
    () => {
      const { repository, runLuna } = createRepository()
      // This repository has a security policy with a title of its own, so
      // the section is installed without its title.
      const existing = readFileSync(
        join(testFolder, 'fixtures/existing/SECURITY.md'),
        'utf8'
      )
      write(repository, 'SECURITY.md', existing)
      installAll(
        runLuna,
        [foundations[2], foundations[0], foundations[1]],
        ['securityPolicyTitle=false']
      )
      const merged = read(repository, 'SECURITY.md')
      assert.ok(merged.startsWith(existing), 'The existing policy changed.')
      assert.match(merged, /BEGIN Lunapack vulnerability reporting/)
      assert.equal(merged.match(/^# /gm).length, 1)

      // The policy that the pack writes into a repository without a
      // SECURITY.md is checked here as well, as a second file.
      const empty = createRepository()
      install(empty.runLuna, 'security-disclosure', contact)
      const created = read(empty.repository, 'SECURITY.md')
      assert.equal(created.match(/^# /gm).length, 1)
      assert.match(created, /^# Security policy$/m)
      write(repository, 'examples/new/SECURITY.md', created)

      removeCatalog(repository)
      seedGitleaks(repository)
      installPackages(repository)

      // The files of the security packs pass markdownlint, Prettier, the
      // spelling check and the link check of the documentation foundation.
      const lint = run(repository, 'pwsh', [
        '-NoLogo',
        '-NoProfile',
        '-File',
        join(repository, 'lint.ps1')
      ])
      assert.equal(lint.exitCode, 0, lint.output)
      assert.match(lint.output, /3 step\(s\) succeeded/)

      git(repository, 'add', '--all')
      const staged = git(repository, 'diff', '--cached', '--name-only')
      assert.doesNotMatch(staged, /node_modules\/|\.tools\//)
      const commit = run(repository, 'git', [
        'commit',
        '--message',
        'build: Add the foundations'
      ])
      assert.equal(commit.exitCode, 0, commit.output)
      assert.match(commit.output, /no leaks found/)
      assert.equal(git(repository, 'status', '--porcelain'), '')

      // The secret scan runs before lint-staged and stops the commit.
      write(
        repository,
        'docs/settings.md',
        `# Settings\n\n\`${fakeSecretFile.trim()}\`\n`
      )
      git(repository, 'add', 'docs/settings.md')
      const stopped = run(repository, 'git', [
        'commit',
        '--message',
        'docs: Add settings'
      ])
      assert.notEqual(
        stopped.exitCode,
        0,
        `The commit passed:\n${stopped.output}`
      )
      assert.match(stopped.output, /secret-scan: the scan found a secret/)
      assert.doesNotMatch(stopped.output, /lint-staged/i)

      // The scans have nothing to report for what the foundations installed.
      assert.equal(script(repository, 'secret-scan').exitCode, 0)
    }
  )
})

describe('the GitHub workflow packs', () => {
  const workflows = [
    ['github-gitleaks-workflow', 'secret-scan.yml', 'secret-scan.ps1'],
    [
      'github-dependency-scan-workflow',
      'dependency-scan.yml',
      'dependency-scan.ps1'
    ],
    ['github-license-check-workflow', 'license-check.yml', 'license-check.ps1']
  ]

  for (const [pack, file, entryPoint] of workflows) {
    it(`${pack} installs a workflow that is well formed`, { skip }, () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, pack)
      const path = `.github/workflows/${file}`
      const text = read(repository, path)
      const workflow = parseYaml(text, path)

      // The workflow starts the script that the pack brings with it.
      assert.ok(existsSync(join(repository, 'eng/security', entryPoint)))
      assert.ok(text.includes(`run: ./eng/security/${entryPoint}`))

      assert.equal(typeof workflow.name, 'string')
      assert.ok(
        'pull_request' in workflow.on,
        'It does not run for pull requests.'
      )
      assert.deepEqual(workflow.permissions, { contents: 'read' })
      const jobs = Object.values(workflow.jobs)
      assert.equal(jobs.length, 1)
      for (const job of jobs) {
        assert.equal(job['runs-on'], 'ubuntu-latest')
        assert.ok(job['timeout-minutes'] > 0)
        assert.equal(job.permissions, undefined)
        assert.ok(job.steps.length > 1)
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
      // Every action is pinned to a full commit SHA, with its version as a
      // comment.
      const uses = text.match(/^\s*uses:.*$/gm) ?? []
      assert.ok(uses.length > 0)
      for (const line of uses) {
        assert.match(
          line,
          /uses: [\w.-]+\/[\w./-]+@[0-9a-f]{40} # v\d+\.\d+\.\d+$/
        )
      }

      // actionlint checks more when it is installed.
      const actionlint = process.env.ACTIONLINT ?? 'actionlint'
      if (has(actionlint, ['-version'])) {
        const result = run(repository, actionlint, [path])
        assert.equal(result.exitCode, 0, result.output)
      }
    })
  }

  it(
    'scans the whole history and every push to the default branch',
    { skip: false },
    () => {
      const workflow = parseYaml(
        readFileSync(
          join(
            catalogFolder,
            'github-gitleaks-workflow/1.0.0/targets/.github/workflows/secret-scan.yml'
          ),
          'utf8'
        ),
        'secret-scan.yml'
      )
      assert.deepEqual(workflow.on.push.branches, ['main'])
      assert.equal(workflow.jobs.gitleaks.steps[0].with['fetch-depth'], 0)
    }
  )

  it('scans dependencies on a schedule as well', { skip: false }, () => {
    const workflow = parseYaml(
      readFileSync(
        join(
          catalogFolder,
          'github-dependency-scan-workflow/1.0.0/targets/.github/workflows/dependency-scan.yml'
        ),
        'utf8'
      ),
      'dependency-scan.yml'
    )
    assert.match(workflow.on.schedule[0].cron, /^\d+ \d+ \* \* \*$/)
  })
})
