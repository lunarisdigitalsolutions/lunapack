// Run the unprivileged build locally. Never run the publish job. The baseline
// comes from a real package built by the test, with stand-ins for HTTP reads.
import assert from 'node:assert/strict'
import { copyFileSync } from 'node:fs'
import { join } from 'node:path'
import { test } from 'node:test'

import {
  createWorkspace,
  packFile,
  skipWithoutLuna as skip
} from './support/workspace.mjs'

const id = 'github-publish-nuget'
const workflow = '.github/workflows/publish-nuget.yml'
const script = './eng/github/pack-nuget.ps1'
const project = 'src/Example.Library/Example.Library.csproj'
const output = 'artifacts/nuget'
const npmCi =
  'npm ci --strict-allow-scripts --dangerously-allow-all-scripts=false'

const buildCommands = (text) =>
  [...text.split('\n  publish:\n')[0].matchAll(/^ +run: (.+)$/gm)]
    .map(([, command]) => command)
    .filter((command) => command !== '|')

test('only a manual release from main can obtain the NuGet identity', () => {
  const text = packFile(id, `targets/${workflow}`)
  const [build, publish] = text.split('\n  publish:\n')
  assert.match(build, /push:\n    branches: \[main\]/)
  assert.match(
    build,
    /workflow_dispatch:[\s\S]*?publish:[\s\S]*?type: boolean\n +default: false/
  )
  assert.match(build, /permissions:\n  contents: read/)
  assert.doesNotMatch(build, /id-token:|nuget push|NuGet\/login|secrets\./)
  assert.match(build, /persist-credentials: false/)
  assert.match(build, /REQUESTED: \$\{\{ inputs\.publish \}\}/)
  assert.match(build, /TestingPlatformCommandLineArguments: --report-trx/)
  assert.match(build, /actions\/upload-artifact@/)
  assert.match(publish, /needs: package/)
  assert.match(
    publish,
    /github\.event_name == 'workflow_dispatch' && github\.ref == 'refs\/heads\/main' && inputs\.publish/
  )
  assert.match(publish, /environment: nuget/)
  assert.match(publish, /id-token: write/)
  assert.match(
    publish,
    /actions\/download-artifact@[\s\S]*NuGet\/login@[\s\S]*dotnet nuget push/
  )
  assert.doesNotMatch(
    publish,
    /checkout|dotnet pack|--skip-duplicate|secrets\./
  )
  for (const [, action] of text.matchAll(/uses: (\S+)/g))
    assert.match(action, /@[a-f0-9]{40}$/)
})

test('the package job uses the same locked npm setup as .NET CI', () => {
  const build = packFile(id, `targets/${workflow}`).split('\n  publish:\n')[0]
  const ci = packFile(
    'github-ci-dotnet',
    'targets/.github/workflows/ci-dotnet.yml'
  )
  const nodeSteps = (text) =>
    [
      ...text.matchAll(
        /^      - name: (?:Set up Node\.js|Set up npm [\d.]+|Install the Node\.js packages)\n(?:^ {8}.*\n)*/gm
      )
    ].map(([step]) => step.replace('        shell: bash\n', ''))
  assert.equal(nodeSteps(build).length, 3)
  assert.deepEqual(nodeSteps(build), nodeSteps(ci))
  assert.match(build, /Set up npm [\d.]+\n(?: +.*\n)*? +shell: bash\n/)
})

function install(t, { webTesting = false } = {}) {
  const repo = createWorkspace(t)
  repo.install('dotnet-library')
  repo.install(id)
  if (webTesting) {
    repo.install('foundation-web-testing', ['--parameter', 'tier=core'])
  }
  repo.removeCatalog()
  const run = (command, args, options = {}) =>
    repo.run(command, args, {
      ...options,
      env: { CI: 'false', HUSKY: '0', ...options.env }
    })
  return { ...repo, run }
}

const runBuildStep = (run, command) =>
  run('pwsh', ['-NoProfile', '-Command', `${command}; exit $LASTEXITCODE`], {
    env: {
      CI: 'true',
      Configuration: 'Release',
      TestingPlatformCommandLineArguments:
        command === './test.ps1' ? '--report-trx' : undefined,
      REQUESTED: 'false',
      TEST_DATABASE_URL: undefined,
      TEST_LIVE: undefined
    }
  })

test(
  'the workflow produces an installable archive and an inventory without publishing',
  { skip },
  (t) => {
    const { read, write, run, exists, remove } = install(t)
    run('dotnet', ['restore'])
    run('git', ['add', '--all'])
    const commands = buildCommands(read(workflow)).filter(
      (command) => command !== npmCi
    )
    assert.ok(!exists('package-lock.json'))
    // Only these build commands are safe to execute in this test.
    assert.deepEqual(commands, [
      './eng/github/ci-dotnet.ps1 restore',
      './init.ps1',
      'dotnet build -c Release --no-restore -warnaserror',
      './eng/github/ci-dotnet.ps1 clear-tests',
      './test.ps1',
      './eng/github/ci-dotnet.ps1 check-tests',
      `${script} -ForPublication:($env:REQUESTED -eq 'true')`
    ])
    for (const command of commands) runBuildStep(run, command)
    const inventory = JSON.parse(read(`${output}/bom.json`))
    assert.equal(inventory.bomFormat, 'CycloneDX')
    assert.equal(inventory.metadata.component.name, 'Example.Library')
    assert.equal(inventory.metadata.component.version, '1.0.0')
    assert.ok(exists(`${output}/Example.Library.1.0.0.nupkg`))

    // The consumer restores only from the local output, outside the solution.
    write(
      '../consumer/Smoke.csproj',
      `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup><PackageReference Include="Example.Library" Version="1.0.0" /></ItemGroup>
</Project>`
    )
    write(
      '../consumer/Program.cs',
      'return Example.Library.Pagination.CountPages(51, 25) == 3 ? 0 : 1;'
    )
    write(
      '../consumer/nuget.config',
      `<configuration>
  <packageSources><clear /><add key="local" value="../repository/${output}" /></packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="local"><package pattern="Example.Library" /></packageSource>
  </packageSourceMapping>
</configuration>`
    )
    run('dotnet', [
      'restore',
      '../consumer',
      '--configfile',
      '../consumer/nuget.config',
      '--packages',
      '../consumer/packages'
    ])
    run('dotnet', ['run', '--project', '../consumer', '--no-restore'])

    const check = (args = []) =>
      run('pwsh', ['-NoProfile', '-File', script, ...args], { fails: true })
    assert.match(check(), /Move the previous artifacts\/nuget/)
    remove(output)
    assert.match(check(['-ForPublication']), /Replace the example package ID/)
    write('src/Example.Library/extra.txt', 'Unexpected file')
    write(
      project,
      read(project).replace(
        '</ItemGroup>',
        '<None Update="extra.txt" Pack="true" PackagePath="/" /></ItemGroup>'
      )
    )
    assert.match(check(), /Unexpected package entry: extra\.txt/)
    assert.ok(!exists(output))
  }
)

test(
  'the package job initializes and tests a library with the web testing foundation',
  { skip },
  (t) => {
    const { read, run, exists } = install(t, { webTesting: true })
    run('dotnet', ['restore'])
    runBuildStep(
      run,
      'npm install --package-lock-only --ignore-scripts --no-audit --no-fund'
    )
    const lock = read('package-lock.json')
    assert.ok(!exists('node_modules'))
    run('git', ['add', '--all'])
    const commands = buildCommands(read(workflow))
    const results = new Map()
    for (const command of commands) {
      if (command.startsWith(script)) break
      results.set(command, runBuildStep(run, command))
    }
    assert.ok(results.has(npmCi))
    assert.match(results.get('./init.ps1'), /init: 60-playwright-browsers\.ps1/)
    assert.match(results.get('./test.ps1'), /succeeded: 7/)
    assert.match(results.get('./test.ps1'), /Test Files\s+2 passed/)
    assert.match(
      results.get('./eng/github/ci-dotnet.ps1 check-tests'),
      /7 test\(s\) ran/
    )
    assert.ok(exists('node_modules/@playwright/test/package.json'))
    assert.ok(exists('node_modules/vitest/package.json'))
    assert.equal(read('package-lock.json'), lock)
  }
)

test(
  'NuGet checks fail closed on lookup errors, duplicate releases and incompatible APIs',
  { skip },
  (t) => {
    const { read, run, write, remove, cwd, root } = install(t)
    const sample = read(project).replace(
      '<PackageId>Example.Library',
      '<PackageId>Example.Paging'
    )
    const build = (version) => {
      write(project, sample.replace('<Version>1.0.0', `<Version>${version}`))
      run('dotnet', ['build', project, '-c', 'Release'])
    }
    const check = (status, fails) =>
      run(
        'pwsh',
        [
          '-NoProfile',
          '-Command',
          `
    function Invoke-RestMethod($Uri, [switch]$SkipHttpErrorCheck, $StatusCodeVariable) {
      if ($Uri -cne 'https://api.nuget.org/v3-flatcontainer/example.paging/index.json') { throw $Uri }
      Set-Variable -Name $StatusCodeVariable -Value ${status} -Scope 1
      @{ versions = @('1.0.0', '2.0.0-beta', '0.9.0') }
    }
    function Invoke-WebRequest($Uri, $OutFile) {
      if ($Uri -cne 'https://api.nuget.org/v3-flatcontainer/example.paging/1.0.0/example.paging.1.0.0.nupkg') { throw $Uri }
      Copy-Item -LiteralPath ../baseline.nupkg -Destination $OutFile
    }
    ${script} -ForPublication
  `
        ],
        { fails }
      )
    run('dotnet', ['tool', 'restore'])
    build('1.0.0')
    assert.match(check(503, true), /NuGet returned HTTP 503/)
    check(404, false)
    copyFileSync(
      join(cwd, output, 'Example.Paging.1.0.0.nupkg'),
      join(root, 'baseline.nupkg')
    )
    remove(output)
    assert.match(check(200, true), /already published/)
    build('1.1.0')
    check(200, false)
    remove(output)
    const api = 'src/Example.Library/Pagination.cs'
    write(api, read(api).replace('CountPages', 'PageCount'))
    build('1.1.0')
    assert.match(check(200, true), /error CP\d+.*CountPages/)
    build('2.0.0')
    check(200, false)
  }
)
