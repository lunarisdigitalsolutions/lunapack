import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, unlinkSync, writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { test } from 'node:test'
import { loadConfig } from '../generate-catalog.mjs'

const cli = process.env.LUNA_CLI
const options = { skip: !cli && !process.env.CI }

function fixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'luna-dotnet-'))
  t.after(() => rmSync(root, { recursive: true, force: true, maxRetries: 3 }))
  const cwd = join(root, 'repo')
  mkdirSync(cwd)
  cpSync(loadConfig().catalogFolder, join(cwd, '.catalog'), { recursive: true })
  const env = {
    ...process.env,
    CI: 'false',
    DOTNET_CLI_HOME: root,
    DOTNET_GENERATE_ASPNET_CERTIFICATE: 'false',
    DOTNET_NOLOGO: '1',
    DOTNET_CLI_UI_LANGUAGE: 'en-US',
    HOME: root,
    USERPROFILE: root,
    GIT_CONFIG_GLOBAL: join(root, 'gitconfig'),
    GIT_CONFIG_NOSYSTEM: '1',
    HUSKY: '1',
    LUNAPACK_USER_PROFILE: join(root, 'profile')
  }
  function run(command, args, fails = false) {
    const result = spawnSync(command, args, { cwd, env, encoding: 'utf8', timeout: 120_000 })
    if (result.error) throw result.error
    const output = result.stdout + result.stderr
    assert.equal(result.status === 0, !fails, `${command} ${args.join(' ')}\n${output}`)
    return output.trim()
  }
  const luna = (...args) => run(resolve(cli), [...args, '--suppress-next-steps'])
  const install = (id, ...args) =>
    luna('install', id, '--scripts', 'skip', '--skip-instructions', ...args)
  const file = (name) => join(cwd, name)
  const read = (name) => readFileSync(file(name), 'utf8')
  run('git', ['init', '-q'])
  luna('init')
  luna('sources', 'add', 'local', 'catalog', '.catalog')
  return { file, read, run, luna, install }
}

test('locked restore, audit policy and clock diagnostics', options, (t) => {
  const { file, read, run, install } = fixture(t)
  install('dotnet-repository')
  mkdirSync(file('app'))
  writeFileSync(file('app/App.csproj'), '<Project Sdk="Microsoft.NET.Sdk" />\n')
  const sources = run('dotnet', ['nuget', 'list', 'source', '--format', 'Short'])
  assert.equal(sources, 'E https://api.nuget.org/v3/index.json')
  run('dotnet', ['restore', 'app'])
  const lock = read('app/packages.lock.json')
  assert.match(lock, /Microsoft.CodeAnalysis.BannedApiAnalyzers/)
  run('dotnet', ['restore', 'app', '--locked-mode'])
  assert.equal(read('app/packages.lock.json'), lock)
  const audit = JSON.parse(run('dotnet', [
    'msbuild', 'app/App.csproj', '-getProperty:NuGetAudit,NuGetAuditMode,WarningsAsErrors'
  ])).Properties
  assert.equal(audit.NuGetAudit, 'true')
  assert.equal(audit.NuGetAuditMode, 'all')
  for (const code of ['NU1901', 'NU1902', 'NU1903', 'NU1904']) {
    assert.ok(audit.WarningsAsErrors.split(';').includes(code))
  }
  const clock = (body) => writeFileSync(file('app/Clock.cs'),
    `namespace Example;\n\ninternal static class Clock\n{\n${body}\n}\n`)
  clock('    internal static DateTimeOffset Read(TimeProvider clock) => clock.GetUtcNow();')
  const build = ['build', 'app', '--no-restore', '--disable-build-servers']
  run('dotnet', build)
  const calls = ['DateTime.Now', 'DateTime.UtcNow', 'DateTimeOffset.Now', 'DateTimeOffset.UtcNow']
  clock(calls.map((call, i) => `    internal static ${call.split('.')[0]} Read${i}() => ${call};`).join('\n'))
  const diagnostics = run('dotnet', build, true)
  for (const call of calls) {
    assert.ok(diagnostics.includes(`error RS0030: The symbol '${call}'`), diagnostics)
  }
  writeFileSync(file('app/App.csproj'), `<Project Sdk="Microsoft.NET.Sdk">
    <ItemGroup><PackageReference Remove="Meziantou.Analyzer" /></ItemGroup>
  </Project>`)
  assert.match(run('dotnet', ['restore', 'app', '-p:CI=true'], true), /NU1004/)
})

test('Git invokes shared steps without npm and propagates failures', options, (t) => {
  const { file, run, install } = fixture(t)
  install('dotnet-husky')
  assert.ok(!existsSync(file('package.json')))
  const init = () => run('pwsh', ['-NoProfile', '-File', './init.ps1'])
  writeFileSync(file('.git/hooks/pre-commit'), '# custom hook\n')
  assert.match(run('pwsh', ['-NoProfile', '-File', './init.ps1'], true), /Integrate existing Git hooks/)
  assert.equal(readFileSync(file('.git/hooks/pre-commit'), 'utf8'), '# custom hook\n')
  unlinkSync(file('.git/hooks/pre-commit'))
  init()
  init()
  assert.equal(run('git', ['config', '--local', 'core.hooksPath']), '.husky/dotnet')
  run('git', ['hook', 'run', 'pre-commit'])
  writeFileSync(file('.husky/pre-commit.d/99-test.sh'), 'echo rejected >&2\nexit 1\n')
  assert.match(run('git', ['hook', 'run', 'pre-commit'], true), /rejected/)
  run('git', ['config', '--local', 'core.hooksPath', '.husky/_'])
  init()
  assert.equal(run('git', ['config', '--local', 'core.hooksPath']), '.husky/_')
})

test('starter hook must be activated before .NET initialization', options, (t) => {
  const { file, read, run, install } = fixture(t)
  install('starter-repository', '--parameter', 'projectName=Example')
  const hook = read('.husky/pre-commit')
  install('dotnet-husky')
  const init = () => run('pwsh', ['-NoProfile', '-File', './init.ps1'], true)
  assert.match(init(), /manager is not active/)
  assert.equal(read('.husky/pre-commit'), hook)
  assert.equal(run('git', ['config', '--default', '.git/hooks', '--get', 'core.hooksPath']), '.git/hooks')
  // Activate the starter's real npm manager, then exercise its shared hook.
  const npm = ['exec', '--yes', '--package', 'husky@9.1.7', '--', 'husky']
  if (process.platform === 'win32') run('cmd.exe', ['/d', '/c', 'npm', ...npm])
  else run('npm', npm)
  run('pwsh', ['-NoProfile', '-File', './init.ps1'])
  assert.equal(run('git', ['config', '--local', 'core.hooksPath']), '.husky/_')
  assert.equal(read('.husky/pre-commit'), hook)
  for (const name of readdirSync(file('.husky/pre-commit.d'))) {
    if (name.endsWith('.sh')) writeFileSync(file(`.husky/pre-commit.d/${name}`), 'exit 0\n')
  }
  writeFileSync(file('.husky/pre-commit.d/99-test.sh'), 'echo starter-hook-ran >&2\nexit 1\n')
  assert.match(run('git', ['hook', 'run', 'pre-commit'], true), /starter-hook-ran/)
})

test('removing .NET preserves the starter and shared hooks', options, (t) => {
  const { file, read, install, luna } = fixture(t)
  install('starter-repository', '--parameter', 'projectName=Example')
  const hook = read('.husky/pre-commit')
  const manifest = read('package.json')
  install('dotnet-tools')
  install('dotnet-repository')
  assert.equal(read('.husky/pre-commit'), hook)
  assert.ok(JSON.parse(read('dotnet-tools.json')).tools.husky)
  luna('uninstall', 'dotnet-repository', '--scripts', 'skip', '--skip-instructions')
  assert.equal(read('.husky/pre-commit'), hook)
  assert.equal(read('package.json'), manifest)
  assert.ok(existsSync(file('init.ps1')))
  assert.ok(!existsSync(file('.husky/pre-commit.d/10-dotnet-tools.sh')))
  const { tools } = JSON.parse(read('dotnet-tools.json'))
  assert.ok(tools.csharpier)
  // Luna retains merged JSON keys. Only the hook and its setup are removed.
  assert.ok(tools.husky)
  assert.ok(!existsSync(file('eng/tasks/init.d/20-dotnet-husky.ps1')))
  assert.ok(existsSync(file('eng/tasks/init.d/10-dotnet-tools.ps1')))
})
