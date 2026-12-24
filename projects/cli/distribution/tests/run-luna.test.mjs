import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  chmodSync,
  cpSync,
  mkdirSync,
  mkdtempSync,
  realpathSync,
  rmSync,
  symlinkSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, relative, resolve } from 'node:path'
import test from 'node:test'
import { packageName, targetForPlatform } from '../package-distribution.mjs'

const launcherSource = resolve(import.meta.dirname, '..', 'run-luna.mjs')

// Mirrors a global npm installation on Linux and macOS: the launcher lives in
// <prefix>/lib/node_modules and <prefix>/bin/luna is a relative symbolic link
// to it.
function stageLauncher(t) {
  const prefix = realpathSync(
    mkdtempSync(join(tmpdir(), 'luna-launcher-test-'))
  )
  t.after(() => rmSync(prefix, { recursive: true, force: true }))

  const scope = join(prefix, 'lib', 'node_modules', '@lunarisdigitalsolutions')
  const launcher = join(scope, 'lunapack', 'run-luna.mjs')
  mkdirSync(dirname(launcher), { recursive: true })
  cpSync(launcherSource, launcher)

  return { launcher, prefix, scope }
}

function installLauncher(t) {
  const installation = stageLauncher(t)
  const link = join(installation.prefix, 'bin', 'luna')
  mkdirSync(dirname(link))
  try {
    symlinkSync(relative(dirname(link), installation.launcher), link, 'file')
  } catch (error) {
    if (error.code !== 'EPERM') {
      throw error
    }

    t.skip('This host does not allow creating symbolic links.')
    return undefined
  }

  return { ...installation, link }
}

function run(script, ...launcherArguments) {
  return spawnSync(process.execPath, [script, ...launcherArguments], {
    encoding: 'utf8'
  })
}

test('Scenario_StartedThroughSymbolicLink_LauncherReportsMissingPackage', (t) => {
  const installation = installLauncher(t)
  if (!installation) {
    return
  }

  const result = run(installation.link, '--version')

  assert.equal(result.status, 1)
  assert.match(result.stderr, /^luna: Missing @lunarisdigitalsolutions\//)
  assert.equal(result.stdout, '')
})

test('Scenario_StartedByRealPath_LauncherReportsMissingPackage', (t) => {
  const installation = stageLauncher(t)

  const result = run(installation.launcher, '--version')

  assert.equal(result.status, 1)
  assert.match(result.stderr, /^luna: Missing @lunarisdigitalsolutions\//)
})

test('Scenario_StartedThroughSymbolicLink_LauncherForwardsArgumentsAndExitCode', (t) => {
  const target = targetForPlatform(process.platform, process.arch)
  if (process.platform === 'win32' || !target) {
    t.skip('Needs a host that runs a shell script as the Luna binary.')
    return
  }

  const installation = installLauncher(t)
  if (!installation) {
    return
  }

  const binaryPackage = join(
    installation.scope,
    packageName(target).split('/')[1]
  )
  mkdirSync(binaryPackage)
  writeFileSync(
    join(binaryPackage, 'package.json'),
    JSON.stringify({ name: packageName(target), version: '1.2.3' })
  )
  const binary = join(binaryPackage, target.binary)
  writeFileSync(binary, '#!/bin/sh\necho "fake luna $*"\nexit 7\n')
  chmodSync(binary, 0o755)

  const result = run(installation.link, 'publish', '--dry-run')

  assert.equal(result.stderr, '')
  assert.equal(result.stdout, 'fake luna publish --dry-run\n')
  assert.equal(result.status, 7)
})

test('Scenario_ImportedAsModule_LauncherDoesNotRun', () => {
  const result = spawnSync(
    process.execPath,
    [
      '--input-type=module',
      '--eval',
      `await import(${JSON.stringify(new URL('../run-luna.mjs', import.meta.url).href)})`
    ],
    { encoding: 'utf8' }
  )

  assert.equal(result.status, 0)
  assert.equal(result.stdout, '')
  assert.equal(result.stderr, '')
})
