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

// Copies the files that the pack copies into a folder.
function installPack(folder) {
  mkdirSync(folder, { recursive: true })
  for (const file of pack.managedFiles) {
    if (file.strategy.type === 'copy') {
      cpSync(join(pack.folder, file.source), join(folder, file.target))
    }
  }
}

// A folder with the files of the pack that is not in a Git repository.
function createFolderWithoutGit() {
  const root = mkdtempSync(join(tmpdir(), 'luna-tasks-'))
  temporaryFolders.push(root)
  const folder = join(root, 'folder')
  installPack(folder)
  return { root, folder }
}

// A repository with the files that the pack copies, and one commit on "main".
// With a subfolder, the pack is installed there and not in the top folder of
// the repository. Returns the folder that has the root scripts.
function createRepository(subfolder = '') {
  const root = mkdtempSync(join(tmpdir(), 'luna-tasks-'))
  temporaryFolders.push(root)
  const repository = join(root, 'repository')
  mkdirSync(repository)
  installPack(join(repository, subfolder))
  git(repository, 'init', '--quiet', '--initial-branch', 'main')
  git(repository, 'config', 'user.name', 'Fixture')
  git(repository, 'config', 'user.email', 'fixture@example.com')
  git(repository, 'config', 'core.autocrlf', 'false')
  git(repository, 'config', 'commit.gpgsign', 'false')
  write(repository, 'committed.md')
  git(repository, 'add', '--all')
  git(repository, 'commit', '--quiet', '--message', 'Initial commit')
  return join(repository, subfolder)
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

function runPwsh(cwd, args, env = {}) {
  const result = spawnSync('pwsh', ['-NoLogo', '-NoProfile', ...args], {
    cwd,
    encoding: 'utf8',
    env: { ...process.env, ...env },
    timeout: 120_000
  })
  if (result.error) {
    throw result.error
  }
  return {
    exitCode: result.status,
    output: `${result.stdout}${result.stderr}`.trim()
  }
}

function runTask(repository, task, ...args) {
  return runPwsh(repository, [
    '-File',
    join(repository, `${task}.ps1`),
    ...args
  ])
}

// Runs a task from a session that has the strictest PowerShell checks on.
// Scripts that the session calls inherit them.
function runTaskInStrictMode(repository, task, ...args) {
  // Parameter names stay bare. A quoted name would be a value.
  const quoted = [`./${task}.ps1`, ...args].map((value) =>
    value.startsWith('-') ? value : `'${value}'`
  )
  return runPwsh(repository, [
    '-Command',
    `Set-StrictMode -Version Latest; & ${quoted.join(' ')}; exit $LASTEXITCODE`
  ])
}

// Commits the step scripts, so that they are not staged or changed files.
function commitSteps(repository) {
  git(repository, 'add', '--all')
  git(repository, 'commit', '--quiet', '--message', 'Add step')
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

    it('orders steps by character code, not by culture', { skip }, () => {
      const repository = createRepository()
      // A culture-aware sort puts "a" before "B". Character codes do not.
      addRecordingStep(repository, 'lint', '10-a.ps1')
      addRecordingStep(repository, 'lint', '10-B.ps1')
      addRecordingStep(repository, 'lint', '10_c.ps1')

      const result = runTask(repository, 'lint')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), [
        '10-B.ps1|lint|all|<all>|',
        '10-a.ps1|lint|all|<all>|',
        '10_c.ps1|lint|all|<all>|'
      ])
    })

    it(
      'passes an argument without a name on to the steps',
      {
        skip
      },
      () => {
        const repository = createRepository()
        for (const task of tasks) {
          addRecordingStep(repository, task, '10-step.ps1')
        }

        // The first argument must not become the scope or the base ref.
        for (const task of tasks) {
          const result = runTask(repository, task, 'staged', 'README.md')
          assert.equal(result.exitCode, 0, result.output)
        }

        assert.deepEqual(
          recordedSteps(repository),
          tasks.map((task) => `10-step.ps1|${task}|all|<all>|staged,README.md`)
        )
      }
    )

    it(
      'passes arguments on to the steps next to a scope',
      {
        skip
      },
      () => {
        const repository = createRepository()
        addRecordingStep(repository, 'lint', '10-step.ps1')
        commitSteps(repository)
        write(repository, 'staged.md')
        git(repository, 'add', 'staged.md')

        const result = runTask(
          repository,
          'lint',
          'first',
          '-Scope',
          'staged',
          '--fix'
        )

        assert.equal(result.exitCode, 0, result.output)
        assert.deepEqual(recordedSteps(repository), [
          '10-step.ps1|lint|staged|staged.md|first,--fix'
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

    it('passes the new name of a renamed file', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')
      write(repository, '.gitignore', 'steps.log\n')
      write(repository, 'old name.md', 'A file that gets another name.\n')
      write(repository, 'other.md', 'Another file that gets another name.\n')
      commitSteps(repository)
      markOriginMain(repository)
      mkdirSync(join(repository, 'docs'))
      git(repository, 'mv', 'old name.md', 'docs/new name.md')
      git(repository, 'commit', '--quiet', '--message', 'Rename one file')
      git(repository, 'mv', 'other.md', 'renamed.md')

      const staged = runTask(repository, 'lint', '-Scope', 'staged')
      const changed = runTask(repository, 'lint', '-Scope', 'changed')

      assert.equal(staged.exitCode, 0, staged.output)
      assert.equal(changed.exitCode, 0, changed.output)
      assert.deepEqual(recordedSteps(repository), [
        '10-step.ps1|lint|staged|renamed.md|',
        '10-step.ps1|lint|changed|docs/new name.md,renamed.md|'
      ])
    })

    it(
      'leaves out a staged file that was deleted from disk',
      {
        skip
      },
      () => {
        const repository = createRepository()
        addRecordingStep(repository, 'format', '10-step.ps1')
        write(repository, '.gitignore', 'steps.log\n')
        commitSteps(repository)
        markOriginMain(repository)
        write(repository, 'gone.md')
        write(repository, 'kept.md')
        git(repository, 'add', 'gone.md', 'kept.md')
        rmSync(join(repository, 'gone.md'))

        const staged = runTask(repository, 'format', '-Scope', 'staged')
        const changed = runTask(repository, 'format', '-Scope', 'changed')

        assert.equal(staged.exitCode, 0, staged.output)
        assert.equal(changed.exitCode, 0, changed.output)
        assert.deepEqual(recordedSteps(repository), [
          '10-step.ps1|format|staged|kept.md|',
          '10-step.ps1|format|changed|kept.md|'
        ])
      }
    )

    it(
      'runs no step when the only staged file was deleted from disk',
      {
        skip
      },
      () => {
        const repository = createRepository()
        addRecordingStep(repository, 'format', '10-step.ps1')
        commitSteps(repository)
        write(repository, 'gone.md')
        git(repository, 'add', 'gone.md')
        rmSync(join(repository, 'gone.md'))

        const result = runTask(repository, 'format', '-Scope', 'staged')

        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /nothing to do\. There are no staged files/)
        assert.deepEqual(recordedSteps(repository), [])
      }
    )

    it('passes changed files that have spaces in their path', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')
      write(repository, '.gitignore', 'steps.log\n')
      commitSteps(repository)
      markOriginMain(repository)
      write(repository, 'my docs/in commit.md')
      git(repository, 'add', '--all')
      git(repository, 'commit', '--quiet', '--message', 'Add a file')
      write(repository, 'my docs/in index.md')
      git(repository, 'add', '--all')
      write(repository, 'my docs/not tracked.md')
      write(repository, 'committed.md', 'changed in the working tree\n')

      const result = runTask(repository, 'lint', '-Scope', 'changed')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(repository), [
        '10-step.ps1|lint|changed|committed.md,my docs/in commit.md,my docs/in index.md,my docs/not tracked.md|'
      ])
    })

    it(
      'keeps files whose names differ only in case, in character code order',
      {
        skip
      },
      () => {
        const repository = createRepository()
        addRecordingStep(repository, 'lint', '10-step.ps1')
        write(repository, '.gitignore', 'steps.log\n')
        commitSteps(repository)
        markOriginMain(repository)
        // Where the file system ignores case, the second write goes to the
        // first file. The index entries make Git report both names anyway.
        write(repository, 'Notes.md', 'notes\n')
        write(repository, 'notes.md', 'notes\n')
        write(repository, 'apple.md', 'apple\n')
        write(repository, 'Zebra.md', 'zebra\n')
        const blob = git(repository, 'hash-object', '-w', 'notes.md')
        for (const name of ['Notes.md', 'notes.md']) {
          git(
            repository,
            'update-index',
            '--add',
            '--cacheinfo',
            `100644,${blob},${name}`
          )
        }

        const result = runTask(repository, 'lint', '-Scope', 'changed')

        assert.equal(result.exitCode, 0, result.output)
        // A culture-aware sort gives apple, Notes or notes, Zebra and drops
        // one of the two names.
        assert.deepEqual(recordedSteps(repository), [
          '10-step.ps1|lint|changed|Notes.md,Zebra.md,apple.md,notes.md|'
        ])
      }
    )

    it('selects the same files from a subfolder', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')
      write(repository, '.gitignore', 'steps.log\n')
      commitSteps(repository)
      markOriginMain(repository)
      write(repository, 'sub/staged.md')
      write(repository, 'top.md')
      git(repository, 'add', 'sub/staged.md', 'top.md')
      write(repository, 'sub/untracked.md')

      for (const scope of ['staged', 'changed']) {
        const result = runPwsh(join(repository, 'sub'), [
          '-File',
          join(repository, 'lint.ps1'),
          '-Scope',
          scope
        ])
        assert.equal(result.exitCode, 0, result.output)
      }

      // The paths stay relative to the folder of the root scripts.
      assert.deepEqual(recordedSteps(repository), [
        '10-step.ps1|lint|staged|sub/staged.md,top.md|',
        '10-step.ps1|lint|changed|sub/staged.md,sub/untracked.md,top.md|'
      ])
    })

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

  describe('installed below the top folder of the Git repository', () => {
    // The Git repository is two folders above the root scripts.
    const subfolder = 'services/api'
    const topOf = (folder) => dirname(dirname(folder))

    it('passes staged files relative to the root scripts', { skip }, () => {
      const folder = createRepository(subfolder)
      const top = topOf(folder)
      addRecordingStep(folder, 'format', '10-step.ps1')
      commitSteps(top)
      write(folder, 'src/staged.md')
      write(folder, 'staged too.md')
      write(folder, 'unstaged.md')
      write(top, 'outside.md')
      write(top, 'services/web/outside.md')
      git(top, 'add', '--all')
      git(top, 'reset', '--quiet', '--', `${subfolder}/unstaged.md`)

      const result = runTask(folder, 'format', '-Scope', 'staged')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(folder), [
        '10-step.ps1|format|staged|src/staged.md,staged too.md|'
      ])
    })

    it('passes changed files relative to the root scripts', { skip }, () => {
      const folder = createRepository(subfolder)
      const top = topOf(folder)
      addRecordingStep(folder, 'lint', '10-step.ps1')
      write(top, '.gitignore', 'steps.log\n')
      commitSteps(top)
      markOriginMain(top)
      write(folder, 'in-commit.md')
      write(top, 'outside-in-commit.md')
      git(top, 'add', '--all')
      git(top, 'commit', '--quiet', '--message', 'Change both folders')
      write(folder, 'in-index.md')
      git(top, 'add', '--all')
      write(folder, 'src/untracked.md')
      write(top, 'outside-untracked.md')
      write(top, 'committed.md', 'changed outside the folder\n')

      const result = runTask(folder, 'lint', '-Scope', 'changed')

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(folder), [
        '10-step.ps1|lint|changed|in-commit.md,in-index.md,src/untracked.md|'
      ])
    })

    it(
      'runs no step when only files outside the folder are staged',
      {
        skip
      },
      () => {
        const folder = createRepository(subfolder)
        const top = topOf(folder)
        addRecordingStep(folder, 'lint', '10-step.ps1')
        commitSteps(top)
        write(top, 'outside.md')
        git(top, 'add', '--all')

        const result = runTask(folder, 'lint', '-Scope', 'staged')

        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /nothing to do\. There are no staged files/)
        assert.deepEqual(recordedSteps(folder), [])
      }
    )
  })

  describe('without a Git repository', () => {
    // Git must not find a repository above the temporary folder.
    const isolated = (root) => ({ GIT_CEILING_DIRECTORIES: root })

    it('runs the steps for the all scope', { skip }, () => {
      const { root, folder } = createFolderWithoutGit()
      addRecordingStep(folder, 'lint', '10-step.ps1')

      const result = runPwsh(
        folder,
        ['-File', join(folder, 'lint.ps1')],
        isolated(root)
      )

      assert.equal(result.exitCode, 0, result.output)
      assert.deepEqual(recordedSteps(folder), ['10-step.ps1|lint|all|<all>|'])
    })

    for (const scope of ['staged', 'changed']) {
      it(
        `fails with exit code 2 and one line for the ${scope} scope`,
        {
          skip
        },
        () => {
          const { root, folder } = createFolderWithoutGit()
          addRecordingStep(folder, 'lint', '10-step.ps1')

          const result = runPwsh(
            folder,
            ['-File', join(folder, 'lint.ps1'), '-Scope', scope],
            isolated(root)
          )

          assert.equal(result.exitCode, 2, result.output)
          assert.match(
            result.output,
            new RegExp(
              `^lint: the ${scope} scope needs a Git repository, and '.+' is not inside one\\.$`
            )
          )
          assert.equal(result.output.split(/\r?\n/).length, 1, result.output)
          assert.deepEqual(recordedSteps(folder), [])
        }
      )
    }
  })

  describe('in PowerShell strict mode', () => {
    it('succeeds for every task without step scripts', { skip }, () => {
      const repository = createRepository()
      for (const task of tasks) {
        const result = runTaskInStrictMode(repository, task)
        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, new RegExp(`^${task}: nothing to do`))
      }
    })

    it('runs the steps for every scope', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')
      write(
        repository,
        'eng/tasks/lint.d/20-plain.ps1',
        "Add-Content -Path steps.log -Value 'plain'\n"
      )
      write(repository, '.gitignore', 'steps.log\n')
      commitSteps(repository)
      markOriginMain(repository)
      write(repository, 'staged.md')
      git(repository, 'add', 'staged.md')

      for (const args of [[], ['-Scope', 'staged'], ['-Scope', 'changed']]) {
        const result = runTaskInStrictMode(repository, 'lint', ...args)
        assert.equal(result.exitCode, 0, result.output)
        assert.match(result.output, /lint: 2 step\(s\) succeeded\.$/)
      }

      assert.deepEqual(recordedSteps(repository), [
        '10-step.ps1|lint|all|<all>|',
        'plain',
        '10-step.ps1|lint|staged|staged.md|',
        'plain',
        '10-step.ps1|lint|changed|staged.md|',
        'plain'
      ])
    })

    it('reports a missing base ref and an empty scope', { skip }, () => {
      const repository = createRepository()
      addRecordingStep(repository, 'lint', '10-step.ps1')
      commitSteps(repository)

      const empty = runTaskInStrictMode(repository, 'lint', '-Scope', 'staged')
      const missing = runTaskInStrictMode(
        repository,
        'lint',
        '-Scope',
        'changed'
      )

      assert.equal(empty.exitCode, 0, empty.output)
      assert.match(empty.output, /nothing to do\. There are no staged files/)
      assert.equal(missing.exitCode, 2, missing.output)
      assert.match(missing.output, /base ref 'origin\/main' does not exist/)
    })

    it('returns the exit code of a failing step', { skip }, () => {
      const repository = createRepository()
      write(repository, 'eng/tasks/test.d/10-fails.ps1', 'exit 3\n')

      const result = runTaskInStrictMode(repository, 'test')

      assert.equal(result.exitCode, 3, result.output)
    })
  })
})
