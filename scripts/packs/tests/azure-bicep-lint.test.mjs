// Runs the root lint task with the real Bicep linter on local files. No file
// is deployed and no Azure sign-in is needed.
//
// Set LUNA_CLI to the Luna executable. The Bicep CLI must be on the PATH.
// Without them the test is skipped locally and fails in CI.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdirSync, writeFileSync } from 'node:fs'
import { delimiter, join } from 'node:path'
import { test } from 'node:test'

import { createWorkspace, skipWithoutLuna } from './support/workspace.mjs'

const version = spawnSync('bicep', ['--version'], { encoding: 'utf8' })
const skip =
  skipWithoutLuna ||
  (version.status !== 0 && !process.env.CI
    ? 'the Bicep CLI is not on the PATH'
    : false)

const folder = 'eng/infrastructure'
const good = `param location string

output region string = location
`

test('the lint task runs the Bicep linter', { skip }, (t) => {
  const { root, run, write, read, exists, remove, install, uninstall } =
    createWorkspace(t)
  install('azure-bicep-lint')
  const pwsh = run('pwsh', [
    '-NoProfile',
    '-Command',
    '(Get-Process -Id $PID).Path'
  ]).trim()
  const lint = (options, ...args) =>
    run(pwsh, ['-NoProfile', '-File', './lint.ps1', ...args], options)
  const empty = join(root, 'empty')
  mkdirSync(empty)
  const withoutBicep = { env: { PATH: empty, Path: empty } }

  // Without a Bicep file the task needs no Bicep CLI.
  assert.match(lint(withoutBicep), /There is no Bicep file/)

  write(`${folder}/main.bicep`, good)
  write(`${folder}/modules/app.bicep`, good)
  assert.match(lint(), /1 step\(s\) succeeded/)
  assert.match(
    lint({ ...withoutBicep, fails: true }),
    /2 Bicep file\(s\) cannot be checked, because the Bicep CLI is missing/
  )

  for (const [rule, content] of [
    ['secure-parameter-default', "@secure()\nparam token string = 'abc'\n"],
    [
      'outputs-should-not-contain-secrets',
      '@secure()\nparam token string\noutput token string = token\n'
    ],
    ['secure-secrets-in-params', 'param adminPassword string\n'],
    [
      'no-hardcoded-location',
      "resource group 'Microsoft.Resources/resourceGroups@2024-03-01' = {\n  name: 'example'\n  location: 'westeurope'\n}\ntargetScope = 'subscription'\n"
    ]
  ]) {
    write(`${folder}/modules/app.bicep`, content)
    const output = lint({ fails: true })
    assert.match(output, new RegExp(`Error ${rule}`), output)
    assert.match(
      output,
      /have errors: eng\/infrastructure\/modules\/app\.bicep/
    )
  }

  // Hidden files are linted. Caches of tools and modules are not.
  const secret = 'param adminPassword string\n'
  write(`${folder}/modules/app.bicep`, good)
  const hidden = [`${folder}/.hidden.bicep`, `${folder}/.shared/app.bicep`]
  for (const path of hidden) write(path, secret)
  // A leading dot hides a file on Linux and macOS only.
  if (process.platform === 'win32') {
    for (const path of [...hidden, `${folder}/.shared`]) {
      run('attrib', ['+h', path.replaceAll('/', '\\')])
    }
  }
  for (const cache of ['.bicep', '.terraform', 'node_modules']) {
    write(`${folder}/${cache}/module.bicep`, secret)
  }
  const found = lint({ fails: true })
  for (const path of hidden) assert.ok(found.includes(path), found)
  assert.doesNotMatch(found, /module\.bicep/)
  for (const path of ['.hidden.bicep', '.shared', '.bicep', '.terraform']) {
    remove(`${folder}/${path}`)
  }
  remove(`${folder}/node_modules`)
  write(
    `${folder}/modules/app.bicep`,
    "resource group 'Microsoft.Resources/resourceGroups@2024-03-01' = {\n  name: 'example'\n  location: 'westeurope'\n}\ntargetScope = 'subscription'\n"
  )

  // A scope without an infrastructure file skips the linter.
  write('notes.txt', 'text\n')
  run('git', ['add', 'notes.txt'])
  lint({}, '-Scope', 'staged')
  run('git', ['add', folder])
  lint({ fails: true }, '-Scope', 'staged')

  // A deleted module breaks its caller, although no file of the folder is in
  // the scope. "changed" lints also when it cannot tell.
  run('git', ['reset', '--quiet'])
  write(`${folder}/modules/app.bicep`, good)
  write(
    `${folder}/main.bicep`,
    `${good}module app 'modules/app.bicep' = {\n  name: 'app'\n  params: {\n    location: location\n  }\n}\n`
  )
  run('git', ['add', folder])
  run('git', [
    '-c',
    'user.name=Test',
    '-c',
    'user.email=test@example.com',
    'commit',
    '--quiet',
    '--no-verify',
    '--message',
    'infrastructure'
  ])
  run('git', ['rm', '--quiet', `${folder}/modules/app.bicep`])
  run('git', ['add', 'notes.txt'])
  for (const scope of [['staged'], ['changed', '-Base', 'HEAD']]) {
    const output = lint({ fails: true }, '-Scope', ...scope)
    assert.match(output, /have errors: eng\/infrastructure\/main\.bicep/)
  }
  write(`${folder}/main.bicep`, good)
  write(
    `${folder}/modules/app.bicep`,
    "resource group 'Microsoft.Resources/resourceGroups@2024-03-01' = {\n  name: 'example'\n  location: 'westeurope'\n}\ntargetScope = 'subscription'\n"
  )

  // Azure CLI is the second choice, and only when it already has Bicep.
  const stub = join(root, 'azure')
  mkdirSync(stub)
  const azure = (hasBicep) => {
    writeFileSync(
      join(stub, 'az.ps1'),
      `if ("$args" -eq 'bicep version') { exit ${hasBicep ? 0 : 1} }\nWrite-Host "az $args"\nexit ("$args" -like '*app.bicep' ? 1 : 0)\n`
    )
    const path = [stub, empty].join(delimiter)
    return lint({ fails: true, env: { PATH: path, Path: path } })
  }
  assert.match(azure(false), /the Bicep CLI is missing/)
  assert.match(
    azure(true),
    /az bicep lint --file eng\/infrastructure\/main\.bicep[\s\S]*have errors: eng\/infrastructure\/modules\/app\.bicep/
  )

  remove(folder + '/modules')
  const before = read(`${folder}/main.bicep`)
  uninstall('azure-bicep-lint')
  assert.equal(read(`${folder}/main.bicep`), before)
  assert.ok(!exists(`${folder}/bicepconfig.json`))
  assert.ok(!exists('eng/tasks/lint.d/70-bicep.ps1'))
})
