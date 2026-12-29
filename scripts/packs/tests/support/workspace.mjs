// Creates a repository with the pack catalog as a source, for the tests of
// single packs.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  appendFileSync,
  cpSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'

import { loadConfig } from '../../generate-catalog.mjs'

const luna = process.env.LUNA_CLI ? resolve(process.env.LUNA_CLI) : null

// In CI a missing CLI fails the test instead of skipping it.
export const skipWithoutLuna =
  !luna && !process.env.CI ? 'LUNA_CLI is not set' : false

export const packFile = (id, path) =>
  readFileSync(join(loadConfig().catalogFolder, id, '1.0.0', path), 'utf8')

export function createWorkspace(t, existing = {}) {
  assert.ok(luna, 'Set LUNA_CLI to the Luna executable.')
  const root = mkdtempSync(join(tmpdir(), 'luna-pack-'))
  t.after(() => rmSync(root, { recursive: true, force: true, maxRetries: 5 }))
  const cwd = join(root, 'repository')
  const catalog = join(cwd, '.catalog')
  mkdirSync(cwd)
  const run = (command, args, { fails = false, env = {} } = {}) => {
    const result = spawnSync(command, args, {
      cwd,
      encoding: 'utf8',
      env: {
        ...process.env,
        DOTNET_CLI_UI_LANGUAGE: 'en-US',
        DOTNET_NOLOGO: '1',
        LUNAPACK_USER_PROFILE: join(root, 'profile'),
        MSBUILDDISABLENODEREUSE: '1',
        NO_COLOR: '1',
        ...env
      },
      input: '',
      timeout: 600_000
    })
    if (result.error) throw result.error
    const output = `${result.stdout}${result.stderr}`
    assert.equal(
      result.status !== 0,
      fails,
      `${command} ${args.join(' ')}\n${output}`
    )
    return output
  }
  const write = (path, content) => {
    mkdirSync(dirname(join(cwd, path)), { recursive: true })
    writeFileSync(join(cwd, path), content)
  }
  for (const [path, content] of Object.entries(existing)) write(path, content)
  run('git', ['init', '--quiet', '--initial-branch', 'main'])
  appendFileSync(join(cwd, '.git/info/exclude'), '.catalog/\n')
  const addCatalog = () =>
    cpSync(loadConfig().catalogFolder, catalog, { recursive: true })
  addCatalog()
  const cli = (args, options) =>
    run(luna, [...args, '--suppress-next-steps'], options)
  cli(['init'])
  cli(['sources', 'add', 'local', 'catalog', '.catalog'])
  const quiet = ['--scripts', 'skip', '--skip-instructions']
  return {
    root,
    cwd,
    run,
    write,
    addCatalog,
    removeCatalog: () => rmSync(catalog, { recursive: true }),
    exists: (path) => existsSync(join(cwd, path)),
    read: (path) => readFileSync(join(cwd, path), 'utf8'),
    remove: (path) => rmSync(join(cwd, path), { recursive: true }),
    install: (id, args = [], options) =>
      cli(['install', id, ...quiet, ...args], options),
    uninstall: (id) => cli(['uninstall', id, ...quiet])
  }
}
