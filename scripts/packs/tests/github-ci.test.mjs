// composites.test.mjs covers each pack alone in fresh and existing projects.
// Here both packs share checks with the starter and use real task fragments.
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  cpSync,
  appendFileSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { it } from 'node:test'

import { loadConfig } from '../generate-catalog.mjs'
import { evaluate } from '../../../projects/packs/github-required-check/1.0.0/targets/.github/scripts/required-check.mjs'

const luna = process.env.LUNA_CLI && resolve(process.env.LUNA_CLI)
const skip = !luna && !process.env.CI && 'Set LUNA_CLI to the Luna executable.'

it('keeps the merge-group gate pending until both workflows finish', () => {
  const workflowRuns = [
    {
      id: 1,
      workflow_id: 1,
      event: 'merge_group',
      name: 'Required check',
      status: 'in_progress'
    },
    {
      id: 2,
      workflow_id: 2,
      event: 'merge_group',
      name: 'Web CI',
      status: 'in_progress'
    },
    {
      id: 3,
      workflow_id: 3,
      event: 'merge_group',
      name: 'Documentation CI',
      status: 'in_progress'
    }
  ]
  const result = () => evaluate({ workflowRuns, self: { runId: 1 } })
  assert.equal(result().pending.length, 2)
  workflowRuns[1].status = 'completed'
  workflowRuns[1].conclusion = 'success'
  assert.deepEqual(result().pending, [
    'workflow Documentation CI (in_progress)'
  ])
  workflowRuns[2].status = 'completed'
  workflowRuns[2].conclusion = 'success'
  assert.equal(result().state, 'success')
  workflowRuns[2].conclusion = 'failure'
  assert.equal(result().state, 'failure')
})

it(
  'shares the starter checks and preserves them after removal',
  { skip },
  (t) => {
    assert.ok(luna, 'Set LUNA_CLI to the Luna executable.')
    const root = mkdtempSync(join(tmpdir(), 'luna-ci-'))
    t.after(() => rmSync(root, { recursive: true, force: true, maxRetries: 5 }))
    const cwd = join(root, 'project')
    const profile = join(root, 'profile')
    mkdirSync(cwd)
    mkdirSync(profile)
    const run = (program, ...args) => {
      const { status, stdout, stderr, error } = spawnSync(program, args, {
        cwd,
        encoding: 'utf8',
        env: {
          ...process.env,
          LINK_CHECK_EXTERNAL: 'false',
          LUNAPACK_USER_PROFILE: profile
        }
      })
      if (error) throw error
      assert.equal(status, 0, stdout + stderr)
      return stdout
    }
    const cli = (...args) => run(luna, ...args, '--suppress-next-steps')
    const quiet = ['--scripts', 'skip', '--skip-instructions']
    const install = (id, ...args) => cli('install', id, ...quiet, ...args)
    const read = (file) => readFileSync(join(cwd, file), 'utf8')
    const workflow = (name) => read(`.github/workflows/${name}.yml`)
    const catalog = join(cwd, '.catalog')
    cpSync(loadConfig().catalogFolder, catalog, { recursive: true })
    run('git', 'init', '--quiet', '--initial-branch', 'main')
    appendFileSync(join(cwd, '.git/info/exclude'), '.catalog/\n')
    cli('init')
    cli('sources', 'add', 'local', 'catalog', '.catalog')
    install('starter-repository', '--parameter', 'projectName=Fixture')
    install('foundation-documentation')
    install('docs-link-check')
    install('foundation-web-quality')
    install('foundation-web-testing', '--parameter', 'tier=core')
    const shared = () => [
      workflow('format-check'),
      workflow('required-check'),
      read('.github/scripts/required-check.mjs'),
      read('package.json'),
      read('README.md')
    ]
    const before = shared()
    assert.match(workflow('required-check'), /name: Required checks/)
    assert.match(workflow('format-check'), /name: Check formatting/)
    install('github-ci-web')
    install('github-ci-documentation')
    assert.deepEqual(shared(), before)
    const web = workflow('ci-web')
    const docs = workflow('ci-documentation')
    for (const text of [web, docs]) {
      assert.match(text, /on:\s+pull_request:/)
      assert.match(text, /^\s+merge_group:/m)
      assert.match(text, /run: \.\/lint\.ps1/)
      assert.doesNotMatch(text, /name: Required checks|\.\/format\.ps1/)
    }
    assert.match(web, /node-version: '26'/)
    assert.match(web, /npm-11\.21\.3\.tgz/)
    assert.match(web, /sha512sum --check/)
    assert.deepEqual(
      [...web.matchAll(/run: ([^|\r\n]+)/g)].map((m) => m[1]),
      [
        'npm ci',
        './init.ps1',
        './lint.ps1',
        './test.ps1',
        'npm run build',
        'npm run test:e2e:core'
      ]
    )
    assert.match(
      web,
      /!cancelled\(\)[\s\S]*upload-artifact@[\s\S]*playwright-report\/\s+test-results\//
    )
    assert.ok(JSON.parse(read('package.json')).scripts['test:e2e:core'])
    // Generate the lockfile a consuming project commits, then exercise the
    // documentation workflow's clean install and the actual shared lint task.
    const npm = (args) => {
      const result = spawnSync(`npm ${args}`, {
        cwd,
        shell: true,
        encoding: 'utf8',
        env: { ...process.env, CI: 'true', LINK_CHECK_EXTERNAL: 'false' }
      })
      if (result.error) throw result.error
      assert.equal(result.status, 0, result.stdout + result.stderr)
    }
    npm('install --package-lock-only --ignore-scripts --no-audit --no-fund')
    npm('ci --ignore-scripts --no-audit --no-fund')
    run('pwsh', '-NoProfile', '-File', './lint.ps1')
    const readme = read('README.md')
    writeFileSync(
      join(cwd, 'README.md'),
      `${readme}\n# Invalid second heading\n`
    )
    const invalid = spawnSync('pwsh', ['-NoProfile', '-File', './lint.ps1'], {
      cwd,
      encoding: 'utf8',
      env: { ...process.env, LINK_CHECK_EXTERNAL: 'false' }
    })
    if (invalid.error) throw invalid.error
    assert.notEqual(invalid.status, 0)
    assert.match(invalid.stdout + invalid.stderr, /MD025/)
    writeFileSync(join(cwd, 'README.md'), readme)
    const lock = read('lunapack-lock.yml')
    for (const id of ['github-ci-web', 'github-ci-documentation']) {
      assert.throws(() => install(id), /already installed/)
    }
    assert.equal(read('lunapack-lock.yml'), lock)
    assert.equal(workflow('ci-web'), web)
    assert.equal(workflow('ci-documentation'), docs)

    // Keep the catalog's own action files out of the workflow scan.
    rmSync(catalog, { recursive: true })
    const output = run(
      'pwsh',
      '-NoProfile',
      '-File',
      'eng/github/workflow-hygiene.ps1'
    )
    assert.match(output, /actionlint: no finding/)
    assert.match(output, /zizmor: no finding/)
    cpSync(loadConfig().catalogFolder, catalog, { recursive: true })
    for (const id of ['ci-web', 'ci-documentation']) {
      cli('uninstall', `github-${id}`, ...quiet)
      assert.ok(!existsSync(join(cwd, `.github/workflows/${id}.yml`)))
      assert.deepEqual(shared(), before)
      if (id === 'ci-web') assert.equal(workflow('ci-documentation'), docs)
    }
  }
)
