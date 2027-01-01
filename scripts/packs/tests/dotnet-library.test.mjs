// Exercise the installed solution and the Git hook with real .NET tools.
import assert from 'node:assert/strict'
import { join } from 'node:path'
import { test } from 'node:test'

import {
  createWorkspace,
  skipWithoutLuna as skip
} from './support/workspace.mjs'

test(
  'the library builds and runs its tests without Node packages',
  { skip },
  (t) => {
    const repo = createWorkspace(t)
    repo.install('dotnet-library')
    repo.removeCatalog()
    const env = {
      CI: 'false',
      GIT_CONFIG_GLOBAL: join(repo.root, 'gitconfig'),
      GIT_CONFIG_NOSYSTEM: '1',
      HUSKY: '1'
    }
    const run = (command, args, fails = false) =>
      repo.run(command, args, { env, fails })
    const task = (name, ...args) =>
      run('pwsh', ['-NoProfile', '-File', `./${name}.ps1`, ...args])
    assert.ok(!repo.exists('package.json'))
    run('dotnet', ['build'])
    assert.ok(repo.exists('src/Example.Library/packages.lock.json'))
    assert.ok(repo.exists('tests/Example.Library.UnitTests/packages.lock.json'))
    task('init')
    task('format')
    task('lint')
    assert.match(task('test'), /Example\.Library\.UnitTests\.dll.* passed/)
    run('dotnet', ['pack', '-c', 'Release', '--no-restore'])
    assert.ok(
      repo.exists('src/Example.Library/bin/Release/Example.Library.1.0.0.nupkg')
    )

    const source = 'src/Example.Library/Pagination.cs'
    const original = repo.read(source)
    repo.write(
      source,
      original.replace('class Pagination', 'class   Pagination')
    )
    run('git', ['add', '--', source])
    const hook = ['hook', 'run', 'pre-commit']
    assert.match(run('git', hook, true), /Pagination\.cs/)
    assert.notEqual(repo.read(source), original)
    task('format', '-Scope', 'staged')
    assert.equal(repo.read(source), original)
    run('git', ['add', '--all'])
    run('git', hook)
    run('dotnet', ['restore', '--locked-mode'])
  }
)
