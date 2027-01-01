// The installed starter must work in a new Git repository and next to the
// repository starter. Run local checks only; no settings or publish commands.
import assert from 'node:assert/strict'
import { join } from 'node:path'
import { test } from 'node:test'

import {
  createWorkspace,
  skipWithoutLuna as skip
} from './support/workspace.mjs'

const starter = 'starter-dotnet-library'
const paths = {
  ci: '.github/workflows/ci-dotnet.yml',
  publish: '.github/workflows/publish-nuget.yml',
  notes: '.github/workflows/release-notes.yml',
  updates: '.github/dependabot.yml',
  server: 'eng/testing/integration/DatabaseServer.cs',
  mutation: 'eng/testing/mutation-tests.ps1'
}

function fixture(t) {
  const repo = createWorkspace(t)
  const env = {
    CI: 'false',
    GIT_CONFIG_GLOBAL: join(repo.root, 'gitconfig'),
    GIT_CONFIG_NOSYSTEM: '1',
    HUSKY: '1',
    TEST_DOTNET_ROLES: undefined,
    TEST_DOTNET_TIMEOUT: undefined
  }
  const run = (command, ...args) => repo.run(command, args, { env })
  const task = (name) => run('pwsh', '-NoProfile', '-File', `./${name}.ps1`)
  const install = (name, ...parameters) =>
    repo.install(
      name,
      parameters.flatMap((value) => ['--parameter', value])
    )
  return { ...repo, run, task, install }
}

function exercise({ run, task, exists }) {
  // No hand-written project, lock, build file or source in the fixture.
  run('dotnet', 'build')
  task('init')
  task('format')
  task('lint')
  const result = task('test')
  assert.match(result, /succeeded: 7/)
  assert.match(
    result,
    /Example\.Library\.UnitTests +Example\.Library +100\.0 %/
  )
  run('dotnet', 'restore', '--locked-mode')
  run('dotnet', 'build', '-c', 'Release', '--no-restore')
  task('eng/github/pack-nuget')
  assert.ok(exists('artifacts/nuget/Example.Library.1.0.0.nupkg'))
  assert.ok(exists('artifacts/nuget/bom.json'))
}

test(
  'the default starter builds, checks, tests and packs in an empty clone',
  { skip },
  (t) => {
    const repo = fixture(t)
    const { install, read, exists, run, task } = repo
    install(starter)
    assert.match(read('README.md'), /^# Example Library$/m)
    assert.ok(!exists('package.json'))
    assert.ok(!exists(paths.server))
    assert.ok(!exists(paths.mutation))
    const updates = read(paths.updates)
    assert.match(updates, /package-ecosystem: nuget/)
    assert.match(updates, /package-ecosystem: github-actions/)
    assert.equal(updates.match(/default-days: 5/g)?.length, 2)
    assert.match(read('nuget.config'), /minPublishAgeHours="120"/)
    const lock = read('lunapack-lock.yml')
    for (const part of [
      'foundation-dotnet-testing',
      'dotnet-testing',
      'dotnet-coverage'
    ]) {
      assert.ok(lock.includes(`packPath: ${part}/1.0.1`))
    }
    repo.removeCatalog()
    exercise(repo)
    run('git', 'add', '--all')
    const tracked = run('git', 'ls-files').trim().split(/\r?\n/)
    for (const path of [
      paths.ci,
      paths.publish,
      paths.notes,
      'eng/build/dotnet-testing.props',
      'src/Example.Library/packages.lock.json',
      'tests/Example.Library.UnitTests/packages.lock.json'
    ]) {
      assert.ok(tracked.includes(path), path)
    }
    assert.doesNotMatch(tracked.join('\n'), /(^artifacts\/|\/(bin|obj)\/)/m)
    run(
      'git',
      '-c',
      'user.name=Fixture',
      '-c',
      'user.email=fixture@example.com',
      'commit',
      '-qm',
      'build: Add the library'
    )
    assert.match(task('eng/github/format-check'), /changed no file/)
    const workflows = task('eng/github/workflow-hygiene')
    assert.match(workflows, /actionlint: no finding/)
    assert.match(workflows, /zizmor: no finding/)
  }
)

test(
  'an advanced library keeps the repository starter and its own testing foundation',
  { skip },
  (t) => {
    const repo = fixture(t)
    const { install, uninstall, read, exists, run } = repo
    install(
      'starter-repository',
      'projectName=Page count',
      'ecosystems=github-actions',
      'ecosystems=npm',
      'ecosystems=nuget'
    )
    install('dotnet-repository')
    install(
      'foundation-dotnet-testing',
      'tier=advanced',
      'testDatabase=postgresql'
    )
    const shared = () =>
      [
        'AGENTS.md',
        '.husky/pre-commit',
        'package.json',
        paths.updates,
        paths.server,
        paths.mutation,
        'eng/build/dotnet-testing.props',
        '.github/workflows/required-check.yml'
      ].map(read)
    const before = shared()
    const overview = read('README.md')
    install(starter, 'tier=advanced')
    assert.deepEqual(shared(), before)
    assert.match(read(paths.server), /PostgreSqlBuilder/)
    assert.match(read('README.md'), /^# Page count$/m)
    repo.removeCatalog()
    // Only the project-level prepare script activates the existing npm hook manager.
    for (const command of [
      'npm install --ignore-scripts --no-audit --no-fund',
      'npm run prepare'
    ]) {
      run('pwsh', '-NoProfile', '-Command', `${command}; exit $LASTEXITCODE`)
    }
    exercise(repo)
    assert.equal(
      run('git', 'config', '--local', 'core.hooksPath').trim(),
      '.husky/_'
    )
    repo.addCatalog()
    uninstall(starter)
    assert.deepEqual(shared(), before)
    assert.equal(read('README.md').trim(), overview.trim())
    for (const path of [
      paths.ci,
      paths.publish,
      paths.notes,
      'Library.slnx',
      '.husky/pre-commit.d/30-dotnet.sh'
    ]) {
      assert.ok(!exists(path), path)
    }
    assert.ok(JSON.parse(read('dotnet-tools.json')).tools.cyclonedx)
  }
)
