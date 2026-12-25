// Runs the task scripts of the repository-tasks pack in a temporary Git
// repository and checks the scope selection, the step discovery, and the exit
// codes.
//
// The scripts need PowerShell 7 (pwsh) and Git. Without pwsh the tests are
// skipped locally and fail in CI.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  cpSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { after, describe, it } from 'node:test'

import { loadConfig } from '../generate-catalog.mjs'
import { latestReleases, readCatalog } from '../lib/catalog.mjs'

const pack = latestReleases(readCatalog(loadConfig().catalogFolder)).find(
  (release) => release.id === 'repository-tasks'
)
const tasks = ['init', 'format', 'lint', 'test', 'start', 'clean']
const hasPwsh =
  spawnSync('pwsh', ['-NoLogo', '-NoProfile', '-Command', 'exit 0']).status ===
  0
const skip = hasPwsh ? false : 'pwsh is not installed'

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true })
  }
})

function git(folder, ...args) {
  const result = spawnSync('git', args, { cwd: folder, encoding: 'utf8' })
  assert.equal(
    result.status,
    0,
    `"git ${args.join(' ')}" failed:\n${result.stdout}${result.stderr}`
  )
  return result.stdout.trim()
}

function write(folder, path, content = `${path}\n`) {
  const target = join(folder, path)
  mkdirSync(dirname(target), { recursive: true })
  writeFileSync(target, content)
}

// A repository with the files that the pack copies, and one commit on "main".
function createRepository() {
  const root = mkdtempSync(join(tmpdir(), 'luna-tasks-'))
  temporaryFolders.push(root)
  const repository = join(root, 'repository')
  mkdirSync(repository)
  for (const file of pack.managedFiles) {
    if (file.strategy.type === 'copy') {
      cpSync(join(pack.folder, file.source), join(repository, file.target))
    }
  }
  git(repository, 'init', '--quiet', '--initial-branch', 'main')
  git(repository, 'config', 'user.name', 'Fixture')
  git(repository, 'config', 'user.email', 'fixture@example.com')
  git(repository, 'config', 'core.autocrlf', 'false')
  git(repository, 'config', 'commit.gpgsign', 'false')
  write(repository, 'committed.md')
  git(repository, 'add', '--all')
  git(repository, 'commit', '--quiet', '--message', 'Initial commit')
  return repository
}

// Adds a remote-tracking ref "origin/main" that points to the current commit.
function markOriginMain(repository) {
  git(repository, 'update-ref', 'refs/remotes/origin/main', 'HEAD')
}

// A step that appends one line to steps.log: its name, the scope, and the
// files it received.
function addRecordingStep(repository, task, name) {
  write(
    repository,
    `eng/tasks/${task}.d/${name}`,
    [
      'param($Context)',
      "$files = if ($null -eq $Context.Files) { '<all>' } else { $Context.Files -join ',' }",
      "$extra = $Context.Arguments -join ','",
      `Add-Content -Path steps.log -Value "${name}|$($Context.Task)|$($Context.Scope)|$files|$extra"`,
      ''
    ].join('\n')
  )
}

function runTask(repository, task, ...args) {
  const result = spawnSync(
    'pwsh',
    [
      '-NoLogo',
      '-NoProfile',
      '-File',
      join(repository, `${task}.ps1`),
      ...args
    ],
    { cwd: repository, encoding: 'utf8', timeout: 120_000 }
  )
  if (result.error) {
    throw result.error
  }
  return {
    exitCode: result.status,
    output: `${result.stdout}${result.stderr}`.trim()
  }
}

function recordedSteps(repository) {
  try {
    return readFileSync(join(repository, 'steps.log'), 'utf8')
      .trim()
      .split(/\r?\n/)
  } catch {
    return []
  }
}

describe('repository-tasks', () => {
  it('requires pwsh in CI', () => {
    assert.ok(hasPwsh || !process.env.CI, 'Install PowerShell 7 (pwsh).')
  })

  it('has a root script for every task', () => {
    const targets = pack.managedFiles.map((file) => file.target)
    for (const task of tasks) {
      assert.ok(targets.includes(`${task}.ps1`), `${task}.ps1 is missing.`)
    }
  })

  describe('without step scripts', () => {
    it(
      'succeeds for every task and says that there is nothing to do',
      {
        skip
      },
      () => {
        const repository = createRepository()
        for (const task of tasks) {
          const result = runTask(repository, task)
          assert.equal(result.exitCode, 0, result.output)
          assert.match(result.output, new RegExp(`^${task}: nothing to do`))
        }
      }
    )

    it(
      'succeeds for the staged and changed scopes without a base ref',
      {
        skip
      },
      () => {
        const repository = createRepository()
        for (const task of ['format', 'lint']) {
          for (const scope of ['staged', 'changed']) {
            const result = runTask(repository, task, '-Scope', scope)
            assert.equal(result.exitCode, 0, result.output)
            assert.match(result.output, /nothing to do/)
          }
        }
      }
    )
  })

  describe('step discovery', () => {
    it('runs the steps of the task in file name order', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '50-second.ps1')
      addRecordingStep(repository, 'lint', '10-first.ps1')
      addRecordingStep(repository, 'lint', '90-third.ps1')
      addRecordingStep(repository, 'format', '10-other-task.ps1')
      write(repository, 'eng/tasks/lint.d/20-not-a-step.txt')
      write(repository, 'eng/tasks/lint.d/nested/30-not-a-step.ps1', 'exit 9\n')

      const result = runTask(repository, 'lint')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), [
        '10-first.ps1|lint|all|<all>|',
        '50-second.ps1|lint|all|<all>|',
        '90-third.ps1|lint|all|<all>|'
      ])
      assert.match(result.output, /lint: 3 step\(s\) succeeded\.$/)
    })

    it('runs a step without a param block', { skip }, () => {
      const repository = createRepository()
      write(
        repository,
        'eng/tasks/clean.d/10-plain.ps1',
        "Add-Content -Path steps.log -Value 'plain'\n"
      )

      const result = runTask(repository, 'clean')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), ['plain'])
    })

    it(
      'runs the steps in the repository root from any folder',
      {
        skip
      },
      () => {
        const repository = createRepository()
        addRecordingStep(repository, 'test', '10-step.ps1')
        mkdirSync(join(repository, 'sub'))

        const result = spawnSync(
          'pwsh',
          ['-NoLogo', '-NoProfile', '-File', join(repository, 'test.ps1')],
          { cwd: join(repository, 'sub'), encoding: 'utf8' }
        )

        assert.equal(result.status, 0, `${result.stdout}${result.stderr}`)
        assert.deepEqual(recordedSteps(repository), [
          '10-step.ps1|test|all|<all>|'
        ])
      }
    )

    it('passes unknown arguments on to the steps', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'test', '10-step.ps1')

      const result = runTask(repository, 'test', '--filter', 'Unit')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), [
        '10-step.ps1|test|all|<all>|--filter,Unit'
      ])
    })
  })

  describe('exit codes', () => {
    it('returns the exit code of a failing step and stops', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'test', '10-first.ps1')
      write(repository, 'eng/tasks/test.d/20-fails.ps1', 'exit 3\n')
      addRecordingStep(repository, 'test', '30-never.ps1')

      const result = runTask(repository, 'test')

      assert.equal(result.exitCode, 3, result.output)
      assert.match(result.output, /20-fails\.ps1 failed with exit code 3/)
      assert.deepEqual(recordedSteps(repository), [
        '10-first.ps1|test|all|<all>|'
      ])
    })

    it('fails when a program that a step starts fails', { skip }, () => {
      const repository = createRepository()
      write(
        repository,
        'eng/tasks/lint.d/10-program.ps1',
        "pwsh -NoLogo -NoProfile -Command 'exit 7'\n"
      )

      const result = runTask(repository, 'lint')

      assert.equal(result.exitCode, 7, result.output)
    })

    it('fails with exit code 1 when a step throws', { skip }, () => {
      const repository = createRepository()
      write(repository, 'eng/tasks/init.d/10-throws.ps1', "throw 'broken'\n")
      addRecordingStep(repository, 'init', '20-never.ps1')

      const result = runTask(repository, 'init')

      assert.equal(result.exitCode, 1, result.output)
      assert.match(result.output, /10-throws\.ps1 failed: broken/)
      assert.deepEqual(recordedSteps(repository), [])
    })

    it('fails when a step hits a PowerShell error', { skip }, () => {
      const repository = createRepository()
      write(
        repository,
        'eng/tasks/init.d/10-error.ps1',
        'Get-Item -LiteralPath does-not-exist\n'
      )

      const result = runTask(repository, 'init')

      assert.equal(result.exitCode, 1, result.output)
    })

    it('does not carry an exit code over to the next step', { skip }, () => {
      const repository = createRepository()
      write(
        repository,
        'eng/tasks/lint.d/10-handled.ps1',
        "pwsh -NoLogo -NoProfile -Command 'exit 5'\n$global:LASTEXITCODE = 0\n"
      )
      addRecordingStep(repository, 'lint', '20-next.ps1')

      const result = runTask(repository, 'lint')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), [
        '20-next.ps1|lint|all|<all>|'
      ])
    })
  })

  describe('scope selection', () => {
    it('rejects an unknown scope', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')

      const result = runTask(repository, 'lint', '-Scope', 'everything')

      assert.notEqual(result.exitCode, 0)
      assert.deepEqual(recordedSteps(repository), [])
    })

    it('passes only staged files for the staged scope', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'format', '10-step.ps1')
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'Add step')
      write(repository, 'staged.md')
      write(repository, 'docs/staged too.md')
      write(repository, 'unstaged.md')
      write(repository, 'committed.md', 'changed but not staged\n')
      git(repository, 'add', 'staged.md', 'docs/staged too.md')

      const result = runTask(repository, 'format', '-Scope', 'staged')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), [
        '10-step.ps1|format|staged|docs/staged too.md,staged.md|'
      ])
    })

    it('leaves out a staged deletion', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'Add step')
      git(repository, 'rm', '--quiet', 'committed.md')
      write(repository, 'new.md')
      git(repository, 'add', 'new.md')

      const result = runTask(repository, 'lint', '-Scope', 'staged')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), [
        '10-step.ps1|lint|staged|new.md|'
      ])
    })

    it('runs no step when no file is staged', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'Add step')

      const result = runTask(repository, 'lint', '-Scope', 'staged')

      assert.equal(result.exitCode, 0, result.output)
      assert.match(result.output, /nothing to do\. There are no staged files\./)
      assert.deepEqual(recordedSteps(repository), [])
    })

    it(
      'compares the changed scope with the merge base of origin/main',
      {
        skip
      },
      () => {
        const repository = createRepository()
        addRecordingStep(repository, 'lint', '10-step.ps1')
        git(repository, 'add', '--all')
        git(repository, 'commit', '--quiet', '--message', 'Add step')
        markOriginMain(repository)
        // The base moves on after the branch starts. Its change is not ours.
        git(repository, 'switch', '--quiet', '--create', 'feature')
        git(repository, 'switch', '--quiet', 'main')
        write(repository, 'only-on-main.md')
        git(repository, 'add', '--all')
        git(repository, 'commit', '--quiet', '--message', 'Change main')
        markOriginMain(repository)
        git(repository, 'switch', '--quiet', 'feature')
        write(repository, 'in-commit.md')
        git(repository, 'add', '--all')
        git(repository, 'commit', '--quiet', '--message', 'Change feature')
        write(repository, 'in-index.md')
        git(repository, 'add', 'in-index.md')
        write(repository, 'committed.md', 'changed in the working tree\n')
        write(repository, 'untracked.md')
        // The steps.log of a previous run must not show up as a changed file.
        write(repository, '.gitignore', 'steps.log\n')

        const result = runTask(repository, 'lint', '-Scope', 'changed')

        assert.equal(result.exitCode, 0, result.output)
        assert.deepEqual(recordedSteps(repository), [
          '10-step.ps1|lint|changed|.gitignore,committed.md,in-commit.md,in-index.md,untracked.md|'
        ])
      }
    )

    it('compares the changed scope with another base ref', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'format', '10-step.ps1')
      write(repository, '.gitignore', 'steps.log\n')
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'Add step')
      git(repository, 'branch', 'release')
      write(repository, 'after-release.md')
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'After release')

      const result = runTask(
        repository,
        'format',
        '-Scope',
        'changed',
        '-Base',
        'release'
      )

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), [
        '10-step.ps1|format|changed|after-release.md|'
      ])
    })

    it(
      'fails with exit code 2 when the base ref does not exist',
      {
        skip
      },
      () => {
        const repository = createRepository()
        addRecordingStep(repository, 'lint', '10-step.ps1')

        const result = runTask(repository, 'lint', '-Scope', 'changed')

        assert.equal(result.exitCode, 2, result.output)
        assert.match(result.output, /base ref 'origin\/main' does not exist/)
        assert.deepEqual(recordedSteps(repository), [])
      }
    )

    it('runs no step when nothing changed', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'Add step')
      markOriginMain(repository)

      const result = runTask(repository, 'lint', '-Scope', 'changed')

      assert.equal(result.exitCode, 0, result.output)
      assert.match(
        result.output,
        /nothing to do\. There are no changed files\./
      )
      assert.deepEqual(recordedSteps(repository), [])
    })
  })
})
