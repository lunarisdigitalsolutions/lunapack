import assert from 'node:assert/strict'
import { writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { it } from 'node:test'

import { createWorkspace, skipWithoutLuna } from './support/workspace.mjs'

const pack = 'adopt-hygiene@1.0.0'
const check = 'eng/hygiene/check-format.mjs'
const task = 'eng/tasks/lint.d/15-adopt-hygiene.ps1'
const preCommit = '.husky/pre-commit'
const blame = '.git-blame-ignore-revs'
const attributes = '.gitattributes'
const cleanJson = '{ "value": 1 }\n'
const dirtyJson = '{"value":1}\n'
const manifest = {
  name: 'adoption-fixture',
  private: true,
  scripts: { prepare: 'husky' },
  devDependencies: { husky: '9.1.7', prettier: '3.10.3' }
}
const testOptions = { skip: skipWithoutLuna }

function putCheckFirst(ws) {
  const hook = ws.read(preCommit)
  const marker = hook.indexOf('# BEGIN Lunapack adopt-hygiene')
  assert.ok(marker > 0)
  const firstLine = hook.startsWith('#!') ? hook.indexOf('\n') + 1 : 0
  ws.write(
    preCommit,
    hook.slice(0, firstLine) +
      hook.slice(marker) +
      hook.slice(firstLine, marker)
  )
}

function verifyHook(ws, fails = false) {
  return ws.run(process.execPath, [check, '--verify-hook'], {
    fails,
    env: { XDG_CONFIG_HOME: join(ws.root, 'xdg') }
  })
}

function installTools(ws) {
  const args = [
    'npm',
    'install',
    '--no-audit',
    '--no-fund',
    '--min-release-age=5'
  ]
  const options = {
    env: {
      NPM_CONFIG_CACHE: join(ws.root, 'npm-cache'),
      NPM_CONFIG_USERCONFIG: join(ws.root, 'user.npmrc'),
      NPM_CONFIG_GLOBALCONFIG: join(ws.root, 'global.npmrc')
    }
  }
  if (process.platform === 'win32') {
    ws.run('cmd.exe', ['/d', '/c', ...args], options)
  } else {
    ws.run(args[0], args.slice(1), options)
  }
}

function commit(ws, message, { fails = false } = {}) {
  return ws.run(
    'git',
    [
      '-c',
      'user.name=Pack Tests',
      '-c',
      'user.email=tests@example.com',
      '-c',
      'commit.gpgSign=false',
      'commit',
      '-m',
      message
    ],
    { fails, env: { XDG_CONFIG_HOME: join(ws.root, 'xdg') } }
  )
}

it(
  'installs only new files or marked sections, and removes only its changes',
  testOptions,
  (t) => {
    for (const existing of [
      {},
      {
        [attributes]: '*.cmd text eol=lf\n*.data -text\n',
        [preCommit]: '#!/bin/sh\nprintf "%s\\n" "existing hook"\n',
        [blame]: '# Existing mechanical change\n',
        'package.json': '{"scripts":{"prepare":"node existing.js"}}\n',
        'prettier.config.cjs': 'module.exports = { semi: true }\n',
        '.editorconfig': 'root = true\n[*]\nindent_size = 4\n',
        '.github/copilot-instructions.md': '# Review guidelines\n',
        'AGENTS.md': '# Repository rules\nUse the project conventions.\n',
        'CLAUDE.md': '# Existing Claude instructions\n',
        'legacy.json': dirtyJson
      }
    ]) {
      const ws = createWorkspace(t, existing)
      ws.install(pack)
      const addedPaths = [
        check,
        task,
        preCommit,
        attributes,
        blame,
        'AGENTS.md',
        'CLAUDE.md',
        '.github/copilot-instructions.md'
      ]
      for (const path of addedPaths) assert.ok(ws.exists(path), path)
      for (const [path, content] of Object.entries(existing)) {
        assert.ok(ws.read(path).startsWith(content), path)
        if (
          ![
            attributes,
            preCommit,
            'AGENTS.md',
            'CLAUDE.md',
            '.github/copilot-instructions.md'
          ].includes(path)
        ) {
          assert.equal(ws.read(path), content, path)
        }
      }
      assert.match(ws.read(check), /const mode = 'report'/)
      assert.match(ws.read(preCommit), /BEGIN Lunapack adopt-hygiene/)
      if (existing[attributes]) {
        assert.match(
          ws.run('git', ['check-attr', 'eol', '--', 'sample.cmd']),
          /eol: lf/
        )
      } else {
        assert.ok(!ws.exists('package.json'))
      }

      const snapshot = addedPaths.map(ws.read)
      const lock = ws.read('lunapack-lock.yml')
      // The CLI rejects an unchanged install. It must leave the files alone.
      assert.match(ws.install(pack, [], { fails: true }), /already installed/i)
      assert.deepEqual(addedPaths.map(ws.read), snapshot)
      assert.equal(ws.read('lunapack-lock.yml'), lock)

      ws.uninstall('adopt-hygiene')
      for (const [path, content] of Object.entries(existing)) {
        assert.equal(ws.read(path), content, path)
      }
      for (const path of addedPaths.filter((path) => !(path in existing))) {
        assert.ok(!ws.exists(path) || ws.read(path) === '', path)
      }
    }
  }
)

it(
  'does not replace an existing file at a reserved script path',
  testOptions,
  (t) => {
    const original = 'console.log("custom checker")\n'
    const ws = createWorkspace(t, { [check]: original })
    ws.install(pack, [], { fails: true })
    assert.equal(ws.read(check), original)
    assert.ok(!ws.exists(preCommit))
    assert.ok(!ws.exists(task))
  }
)

it(
  'keeps installed starter and foundation content and parameters',
  testOptions,
  (t) => {
    const ws = createWorkspace(t)
    ws.install('starter-repository@1.0.0', [
      '-p',
      'projectName=Existing Starter',
      '-p',
      'tier=core',
      '-p',
      'securityContact=mailto:security@example.com'
    ])
    ws.install('foundation-web-quality@1.0.0')
    const original = Object.fromEntries(
      [attributes, blame, preCommit, 'AGENTS.md', 'package.json'].map(
        (path) => [path, ws.read(path)]
      )
    )
    ws.install(pack)
    assert.match(ws.read(preCommit), /Lunapack pre-commit fragments/)
    assert.match(ws.read(preCommit), /Lunapack adopt-hygiene/)
    assert.match(ws.read('AGENTS.md'), /# Existing Starter/)
    assert.equal(ws.read('package.json'), original['package.json'])
    ws.uninstall('adopt-hygiene')
    for (const [path, content] of Object.entries(original)) {
      assert.equal(ws.read(path), content, path)
    }
    assert.ok(ws.exists('.husky/pre-commit.d/50-lint-staged.sh'))
    assert.ok(ws.exists('.github/workflows/format-check.yml'))

    ws.run('git', ['add', '--all'])
    commit(ws, 'build: Seed starter and web foundation')
    installTools(ws)
    ws.install(pack, ['-p', 'mode=changed-files'])
    const installedHook = ws.read(preCommit)
    putCheckFirst(ws)
    assert.match(verifyHook(ws), /blocks a failure/)
    ws.write('added.json', dirtyJson)
    ws.run('git', ['add', '--', 'added.json'])
    assert.match(
      commit(ws, 'fix: Reject staged formatting', { fails: true }),
      /Needs formatting: "added\.json"/
    )
    ws.write('added.json', cleanJson)
    ws.run('git', ['add', '--', 'added.json'])
    const accepted = commit(ws, 'fix: Accept staged formatting')
    assert.match(accepted, /Formatting \(changed-files\): 0 finding/)
    assert.match(accepted, /gitleaks|lint-staged/i)
    ws.write(preCommit, installedHook)
    ws.uninstall('adopt-hygiene')
    assert.equal(ws.read(preCommit), original[preCommit])
  }
)

it(
  'runs all rollout modes against actual staged content and through Husky',
  testOptions,
  (t) => {
    const ws = createWorkspace(t, {
      'package.json': `${JSON.stringify(manifest, null, 2)}\n`,
      '.gitignore': '/node_modules/\n',
      '.prettierignore': 'ignored.json\n',
      [preCommit]: '#!/bin/sh\nprintf "%s\\n" "existing hook ran"\n',
      'legacy file.json': dirtyJson,
      'clean.json': cleanJson,
      'ignored.json': dirtyJson
    })
    ws.run('git', ['add', '--all'])
    commit(ws, 'Seed pre-adoption formatting')
    const base = ws.run('git', ['rev-parse', 'HEAD']).trim()
    ws.install(pack)
    assert.match(ws.run(process.execPath, [check]), /report skipped/i)
    assert.match(
      ws.run(process.execPath, [check, '--mode', 'strict'], { fails: true }),
      /Install Prettier.*Git repository root/
    )
    installTools(ws)
    assert.equal(
      ws.run('git', ['config', '--local', 'core.hooksPath']).trim(),
      '.husky/_'
    )
    assert.match(verifyHook(ws), /blocks a failure/)

    const format = (mode, fails = false, ref = base) =>
      ws.run(process.execPath, [check, '--mode', mode, '--base', ref], {
        fails
      })
    assert.match(format('report'), /"legacy file.json"/)
    assert.doesNotMatch(format('report'), /ignored\.json/)
    assert.doesNotMatch(format('changed-files'), /legacy file/)
    assert.doesNotMatch(format('no-regression'), /legacy file/)
    assert.match(format('strict', true), /"legacy file.json"/)
    assert.match(format('no-regression', true, 'missing-base'), /missing-base/)

    ws.write('legacy file.json', '{"value":2}\n')
    ws.run('git', ['add', '--', 'legacy file.json'])
    assert.match(format('changed-files', true), /"legacy file.json"/)
    assert.match(format('no-regression'), /existing.*"legacy file.json"/i)

    ws.write('clean.json', dirtyJson)
    ws.run('git', ['add', '--', 'clean.json'])
    ws.write('clean.json', cleanJson)
    assert.match(format('no-regression', true), /"clean.json"/)
    assert.equal(ws.read('clean.json'), cleanJson)
    assert.equal(ws.run('git', ['show', ':clean.json']), dirtyJson)

    ws.write('new.json', dirtyJson)
    ws.run('git', ['add', '--', 'new.json'])
    assert.match(format('no-regression', true), /"new.json"/)
    const lint = ws.run('pwsh', [
      '-NoProfile',
      '-Command',
      `$env:LUNA_HYGIENE_BASE = '${base}'; & './${task}' @{ RepositoryRoot = $PWD.Path }`
    ])
    assert.match(lint, /Formatting \(report\)/)
    assert.match(lint, /"new.json"/)

    const reportCommit = commit(ws, 'Keep reporting during rollout')
    assert.match(reportCommit, /existing hook ran/)
    assert.match(reportCommit, /"new.json"/)
    ws.uninstall('adopt-hygiene')
    ws.install(pack, ['-p', 'mode=changed-files'])
    ws.write('clean.json', '{"value":3}\n')
    ws.run('git', ['add', '--', 'clean.json'])
    const blockedCommit = commit(ws, 'Reject newly staged formatting', {
      fails: true
    })
    assert.match(blockedCommit, /existing hook ran/)
    assert.match(blockedCommit, /"clean.json"/)
  }
)

it(
  'rejects unstaged rule changes and uses staged rules once the worktree matches',
  testOptions,
  (t) => {
    const ws = createWorkspace(t, {
      'package.json': `${JSON.stringify(manifest, null, 2)}\n`,
      '.gitignore': '/node_modules/\n',
      '.prettierignore': '# Existing exclusions\n',
      'nested/.prettierrc.json': '{}\n',
      'nested/code.json': cleanJson
    })
    writeFileSync(
      join(ws.root, '.editorconfig'),
      '[*.json]\nindent_style = tab\n'
    )
    ws.run('git', ['add', '--all'])
    commit(ws, 'Seed repository formatting rules')
    ws.install(pack)
    installTools(ws)
    ws.write('nested/code.json', dirtyJson)
    ws.run('git', ['add', '--', 'nested/code.json'])
    ws.write('nested/code.json', cleanJson)

    ws.write('.prettierignore', 'nested/code.json\n')
    for (const mode of ['changed-files', 'no-regression', 'strict']) {
      assert.match(
        ws.run(process.execPath, [check, '--mode', mode], { fails: true }),
        /"\.prettierignore".*matching the Git index/
      )
    }
    ws.write('.prettierignore', '# Existing exclusions\n')
    const enforce = () =>
      ws.run(process.execPath, [check, '--mode', 'changed-files'], {
        fails: true
      })

    ws.write('nested/.prettierrc.json', '{ "printWidth": 100 }\n')
    ws.run('git', ['add', '--', 'nested/.prettierrc.json'])
    ws.write('nested/.prettierrc.json', '{ "printWidth": 120 }\n')
    assert.match(
      enforce(),
      /"nested\/\.prettierrc\.json".*matching the Git index/
    )
    ws.write('nested/.prettierrc.json', '{ "printWidth": 100 }\n')

    ws.write('nested/.editorconfig', '[*.json]\nindent_style = tab\n')
    assert.match(enforce(), /"nested\/\.editorconfig".*matching the Git index/)
    ws.remove('nested/.editorconfig')
    ws.write('nested/package.json', '{"prettier":{"tabWidth":4}}\n')
    assert.match(enforce(), /"nested\/package\.json".*matching the Git index/)
    ws.remove('nested/package.json')

    assert.match(enforce(), /Needs formatting: "nested\/code\.json"/)
    ws.write('.prettierignore', 'nested/code.json\n')
    ws.run('git', ['add', '--', '.prettierignore'])
    assert.match(
      ws.run(process.execPath, [check, '--mode', 'changed-files']),
      /0 finding/
    )
    assert.equal(ws.read('nested/code.json'), cleanJson)
    assert.equal(ws.run('git', ['show', ':nested/code.json']), dirtyJson)
  }
)

it(
  'tells a nested-only project where to install Prettier',
  testOptions,
  (t) => {
    const ws = createWorkspace(t, {
      'packages/app/package.json': `${JSON.stringify(manifest, null, 2)}\n`
    })
    ws.install(pack)
    assert.match(ws.run(process.execPath, [check]), /report skipped/i)
    assert.match(
      ws.run(process.execPath, [check, '--mode', 'strict'], { fails: true }),
      /package\.json at the Git repository root/
    )
  }
)

it('rejects activation after an existing terminal exit', testOptions, (t) => {
  const hook = '#!/bin/sh\nprintf "%s\\n" "existing hook ran"\nexit 0\n'
  const ws = createWorkspace(t, {
    'package.json': `${JSON.stringify(manifest, null, 2)}\n`,
    '.gitignore': '/node_modules/\n',
    [preCommit]: hook
  })
  ws.run('git', ['add', '--all'])
  commit(ws, 'Seed the existing hook')
  ws.install(pack, ['-p', 'mode=changed-files'])
  const installedHook = ws.read(preCommit)
  assert.ok(ws.read(preCommit).startsWith(hook))
  installTools(ws)
  const unusable = verifyHook(ws, true)
  assert.match(unusable, /existing hook ran/)
  assert.match(unusable, /did not propagate the formatting check failure/)
  putCheckFirst(ws)
  assert.match(verifyHook(ws), /blocks a failure/)
  ws.write('added.json', dirtyJson)
  ws.run('git', ['add', '--', 'added.json'])
  assert.match(
    commit(ws, 'Reject dirty staged file', { fails: true }),
    /Needs formatting: "added\.json"/
  )
  ws.write('added.json', cleanJson)
  ws.run('git', ['add', '--', 'added.json'])
  assert.match(commit(ws, 'Accept clean staged file'), /existing hook ran/)
  ws.write(preCommit, installedHook)
  ws.uninstall('adopt-hygiene')
  assert.equal(ws.read(preCommit), hook)
})
