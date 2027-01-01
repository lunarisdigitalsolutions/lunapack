// Runs the commands of the .NET workflow in the order of the workflow file,
// next to the packs that a repository is likely to have as well.
//
// composites.test.mjs covers the pack alone in empty and existing
// repositories. This test downloads NuGet and npm packages, actionlint and
// zizmor. Set LUNA_CLI to the Luna executable.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  existsSync,
  mkdirSync,
  mkdtempSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'

import { evaluate } from '../../../projects/packs/github-required-check/1.0.0/targets/.github/scripts/required-check.mjs'
import {
  createWorkspace,
  packFile,
  skipWithoutLuna
} from './support/workspace.mjs'

const workflow = packFile(
  'github-ci-dotnet',
  'targets/.github/workflows/ci-dotnet.yml'
)
const commands = [...workflow.matchAll(/^ +run: (.+)$/gm)]
  .map(([, command]) => command)
  // The one script of several lines sets up npm, as the web workflow does.
  .filter((command) => command !== '|')

test('the workflow runs for the events that the gate waits for', () => {
  assert.match(workflow, /^on:\n {2}pull_request:\n {2}merge_group:\n\n/m)
  assert.deepEqual(commands, [
    './eng/github/ci-dotnet.ps1 restore',
    'npm ci --strict-allow-scripts --dangerously-allow-all-scripts=false',
    './init.ps1',
    './eng/github/ci-dotnet.ps1 build',
    './lint.ps1',
    './eng/github/ci-dotnet.ps1 clear-tests',
    './test.ps1',
    './eng/github/ci-dotnet.ps1 check-tests'
  ])
  const gate = { id: 1, workflow_id: 1, event: 'merge_group' }
  const run = {
    id: 2,
    workflow_id: 2,
    event: 'merge_group',
    name: /^name: (.+)$/m.exec(workflow)[1],
    status: 'in_progress'
  }
  const result = () =>
    evaluate({ workflowRuns: [gate, run], self: { runId: 1 } })
  assert.deepEqual(result().pending, ['workflow .NET CI (in_progress)'])
  Object.assign(run, { status: 'completed', conclusion: 'failure' })
  assert.equal(result().state, 'failure')
  run.conclusion = 'success'
  assert.equal(result().state, 'success')
})

test('npm is set up as in the web workflow', () => {
  const script = (text) =>
    /- name: Set up npm [\s\S]*? {8}run: \|\n((?: {10}.*\n)+)/.exec(
      text.replaceAll('\r\n', '\n')
    )[1]
  const web = packFile('github-ci-web', 'targets/.github/workflows/ci-web.yml')
  assert.equal(script(workflow), script(web))
})

// An older npm ignores the policy flags, so this test needs the pinned one.
const pinned = /npm-([\d.]+)\.tgz/.exec(workflow)[1]
const npm = spawnSync('pwsh', ['-NoProfile', '-Command', 'npm --version'], {
  encoding: 'utf8'
}).stdout.trim()
const oldNpm =
  npm.localeCompare(pinned, 'en', { numeric: true }) < 0
    ? `npm ${npm} is older than ${pinned}`
    : false

test(
  'the install command runs only approved install scripts',
  { skip: !process.env.CI && oldNpm },
  (t) => {
    assert.equal(oldNpm, false)
    const root = mkdtempSync(join(tmpdir(), 'luna-npm-'))
    t.after(() => rmSync(root, { recursive: true, force: true }))
    const write = (path, content) => writeFileSync(join(root, path), content)
    const run = (cwd, command, fails = false) => {
      const result = spawnSync(
        'pwsh',
        ['-NoProfile', '-Command', `${command}; exit $LASTEXITCODE`],
        { cwd: join(root, cwd), encoding: 'utf8' }
      )
      const output = `${result.stdout}${result.stderr}`
      assert.equal(result.status !== 0, fails, `${command}\n${output}`)
      return output
    }
    mkdirSync(join(root, 'dep'))
    mkdirSync(join(root, 'app'))
    write(
      'dep/package.json',
      JSON.stringify({
        name: 'dep',
        version: '1.0.0',
        scripts: {
          postinstall: `node -e "require('fs').writeFileSync(require('path').join(process.env.INIT_CWD,'ran'),'')"`
        }
      })
    )
    run('dep', 'npm pack --pack-destination ../app')
    write(
      'app/package.json',
      JSON.stringify({
        name: 'app',
        version: '1.0.0',
        dependencies: { dep: 'file:dep-1.0.0.tgz' }
      })
    )
    run('app', 'npm install --ignore-scripts --no-audit --no-fund')
    const install = commands.find((command) => command.startsWith('npm ci'))
    const ci = (fails) => {
      rmSync(join(root, 'app/ran'), { force: true })
      const output = run('app', install, fails)
      return { output, ran: existsSync(join(root, 'app/ran')) }
    }
    const unreviewed = () => {
      const { output, ran } = ci(true)
      assert.match(output, /ESTRICTALLOWSCRIPTS/)
      assert.equal(ran, false)
    }

    unreviewed()
    write('app/.npmrc', 'dangerously-allow-all-scripts=true\n')
    unreviewed()
    rmSync(join(root, 'app/.npmrc'))
    run('app', 'npm install-scripts approve dep')
    assert.equal(ci(false).ran, true)
    run('app', 'npm install-scripts deny dep')
    assert.equal(ci(false).ran, false)
  }
)

test(
  'the workflow commands check a .NET solution',
  { skip: skipWithoutLuna },
  (t) => {
    const repository = createWorkspace(t)
    const { run, write, read, exists, remove, install, uninstall } = repository
    install('starter-repository', ['--parameter', 'projectName=Shop'])
    install('dotnet-repository')
    install('foundation-dotnet-testing')
    install('github-ci-web')
    const shared = () =>
      [
        '.github/workflows/ci-web.yml',
        '.github/workflows/format-check.yml',
        '.github/workflows/required-check.yml',
        '.github/scripts/required-check.mjs',
        'README.md',
        '.gitignore',
        'package.json',
        'global.json'
      ].map(read)
    const before = shared()
    for (const id of [
      'github-ci-dotnet',
      'azure-bicep-lint',
      'release-notes'
    ]) {
      install(id)
    }
    assert.deepEqual(shared(), before)
    const lock = read('lunapack-lock.yml')
    assert.match(
      install('github-ci-dotnet', [], { fails: true }),
      /already installed/
    )
    assert.equal(read('lunapack-lock.yml'), lock)

    // The catalog has action files and projects of its own.
    repository.removeCatalog()
    const hygiene = run('pwsh', [
      '-NoProfile',
      '-File',
      'eng/github/workflow-hygiene.ps1'
    ])
    assert.match(hygiene, /actionlint: no finding/)
    assert.match(hygiene, /zizmor: no finding/)

    const step = (command, options = {}) =>
      run(
        'pwsh',
        ['-NoProfile', '-Command', `${command}; exit $LASTEXITCODE`],
        {
          ...options,
          env: { CI: 'true', HUSKY: '0', ...options.env }
        }
      )
    const [restore, npmCi, init, build, lint, clear, runTests, checkTests] =
      commands
    const [, trx] = /TestingPlatformCommandLineArguments: (.+)/.exec(workflow)
    const testEnv = { env: { TestingPlatformCommandLineArguments: trx } }

    assert.match(
      step(restore, { fails: true }),
      /no committed \.NET project\. Commit a project, its packages\.lock\.json and a test project/
    )
    assert.match(step(checkTests, { fails: true }), /no test ran/)

    const project = '<Project Sdk="Microsoft.NET.Sdk" />\n'
    write('src/Shop/Shop.csproj', project)
    const price = `namespace Shop;

public static class Price
{
    public static int Twice(int value) => value * 2;
}
`
    write('src/Shop/Price.cs', price)
    write(
      'tests/Shop.UnitTests/Shop.UnitTests.csproj',
      `<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="../../src/Shop/Shop.csproj" />
  </ItemGroup>
</Project>
`
    )
    write(
      'tests/Shop.UnitTests/PriceTests.cs',
      `namespace Shop.UnitTests;

public class PriceTests
{
    [Test]
    public async Task Twice_doubles_the_value() => await Assert.That(Price.Twice(2)).IsEqualTo(4);
}
`
    )
    run('dotnet', ['new', 'sln', '--name', 'Shop'])
    run('dotnet', ['sln', 'add', 'src/Shop', 'tests/Shop.UnitTests'])
    run('git', ['add', '--all'])

    // NuGet alone would write the missing lock files and go on.
    assert.match(
      step(restore, { fails: true }),
      /no committed packages\.lock\.json for: src\/Shop\/Shop\.csproj, tests\/Shop\.UnitTests/
    )
    run('dotnet', ['restore'], { env: { CI: 'false' } })
    // Lock files that are not committed do not count.
    assert.match(step(restore, { fails: true }), /no committed packages\.lock/)
    step(
      'npm install --package-lock-only --ignore-scripts --no-audit --no-fund'
    )
    run('git', ['add', '--all'])

    for (const command of [restore, npmCi, init, build, lint, clear]) {
      step(command)
    }
    step(runTests, testEnv)
    assert.match(step(checkTests), /1 test\(s\) ran/)
    // The folder that the workflow uploads has the results and the coverage.
    assert.match(workflow, /path: artifacts\/test-results\/$/m)
    const results = run('git', [
      'ls-files',
      '--others',
      '--ignored',
      '--exclude-standard',
      'artifacts/test-results'
    ])
    assert.match(results, /Shop\.UnitTests\/.*report\.html/)
    assert.match(results, /Shop\.UnitTests\/.*\.cobertura\.xml/)

    // An analyzer finding fails the build.
    write('src/Shop/Price.cs', price.replace('value * 2', 'DateTime.Now.Year'))
    assert.match(step(build, { fails: true }), /RS0030/)
    write('src/Shop/Price.cs', price)

    // A stale lock file fails the restore, and the pipeline does not change it.
    const locked = read('src/Shop/packages.lock.json')
    write(
      'src/Shop/Shop.csproj',
      project.replace(
        ' />',
        '><ItemGroup><PackageReference Include="System.IO.Abstractions.TestingHelpers" /></ItemGroup></Project>'
      )
    )
    assert.match(step(restore, { fails: true }), /NU1004/)
    assert.equal(read('src/Shop/packages.lock.json'), locked)

    // A report of skipped tests only, or of no test, does not count.
    const report = (executed) =>
      `<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary><Counters total="1" executed="${executed}" /></ResultSummary></TestRun>\n`
    step(clear)
    write('artifacts/test-results/Shop/empty.trx', report(0))
    write('artifacts/test-results/Shop/report.html', '<html></html>\n')
    assert.match(step(checkTests, { fails: true }), /no test ran/)

    // Both the pipeline and the test task clear stale results, even when the
    // last test project went away and a report was committed by mistake.
    remove('tests')
    write('artifacts/test-results/old.trx', report(1))
    run('git', ['add', '--force', 'artifacts/test-results/old.trx'])
    step(clear)
    assert.ok(!exists('artifacts/test-results/old.trx'))
    write('artifacts/test-results/old.trx', report(1))
    step(runTests, testEnv)
    assert.ok(!exists('artifacts/test-results/old.trx'))
    assert.match(step(checkTests, { fails: true }), /no test ran/)

    repository.addCatalog()
    uninstall('github-ci-dotnet')
    assert.ok(!exists('.github/workflows/ci-dotnet.yml'))
    assert.ok(!exists('eng/github/ci-dotnet.ps1'))
    assert.deepEqual(shared(), before)
  }
)
