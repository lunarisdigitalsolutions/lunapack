import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { cpSync, mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { test } from 'node:test'

import { loadConfig } from '../../../../scripts/packs/generate-catalog.mjs'
import { readCatalog } from '../../../../scripts/packs/lib/catalog.mjs'
import { catalogParameters } from './catalog-parameters.mjs'
import {
  generatePackCatalog,
  installArguments
} from './prepare-pack-catalog.mjs'

const release = (id, fields = {}) => ({
  id,
  version: '1.0.0',
  directInstallable: true,
  dependencies: [],
  parameters: {},
  ...fields
})

const required = { type: 'string', required: true }
const dependency = (id, fields = {}) => ({ id, parameters: {}, ...fields })
const guidance = { 'starter-example': 'Set up an example project.' }

test('publishes the latest released version and links dependency-only packs both ways', () => {
  const packs = generatePackCatalog(
    [
      release('starter-example', {
        dependencies: [dependency('part'), dependency('draft')]
      }),
      release('starter-example', { version: '2.0.0', draft: true }),
      release('part', { directInstallable: false }),
      release('draft', { draft: true })
    ],
    guidance,
    new Set(['starter-example'])
  )
  const [part, starter] = packs
  assert.deepEqual(
    packs.map(({ id }) => id),
    ['part', 'starter-example']
  )
  assert.equal(starter.version, '1.0.0')
  assert.equal(starter.directInstallable, true)
  assert.equal(
    starter.reference,
    '/developer/packs/reference/packs/starter-example'
  )
  assert.deepEqual(
    starter.children.map(({ id }) => id),
    ['part']
  )
  assert.equal(part.directInstallable, false)
  assert.equal(part.installCommand, null)
  assert.equal(part.sourceCommand, null)
  assert.equal(part.reference, null)
  assert.deepEqual(part.usedBy, ['starter-example'])
})

test('links every pack to the source folder of the displayed release', () => {
  const packs = generatePackCatalog(
    [
      release('starter-example', {
        version: '1.2.0',
        dependencies: [dependency('part')]
      }),
      release('starter-example', { version: '2.0.0', draft: true }),
      release('part', { directInstallable: false })
    ],
    guidance,
    new Set()
  )
  const folder =
    'https://github.com/lunarisdigitalsolutions/lunapack/tree/main/projects/packs'
  assert.deepEqual(
    packs.map(({ sourceUrl }) => sourceUrl),
    [`${folder}/part/1.0.0`, `${folder}/starter-example/1.2.0`]
  )
})

test('takes required inputs through the graph and keeps conditional inputs in the table', () => {
  const root = release('starter-example', {
    parameters: { tier: { type: 'enum', default: 'foundational' } },
    dependencies: [dependency('middle')]
  })
  const higherTier = 'tier == "core" || tier == "advanced"'
  const releases = [
    root,
    release('middle', {
      dependencies: [
        dependency('part', {
          parameters: { fixed: '${{ projectName }}', literal: true }
        }),
        dependency('disclosure', { condition: higherTier })
      ]
    }),
    release('part', {
      parameters: {
        projectName: required,
        fixed: required,
        literal: { type: 'bool', required: true }
      }
    }),
    release('disclosure', { parameters: { securityContact: required } })
  ]
  const starter = generatePackCatalog(releases, guidance, new Set()).find(
    ({ id }) => id === root.id
  )
  assert.equal(
    starter.installCommand,
    'luna install starter-example@1.0.0 -p projectName="My project"'
  )
  assert.deepEqual(starter.parameters.map(({ name }) => name).sort(), [
    'projectName',
    'securityContact',
    'tier'
  ])
  assert.deepEqual(
    starter.parameters.find(({ name }) => name === 'securityContact')
      .conditions,
    [higherTier]
  )
  assert.deepEqual(
    Object.fromEntries(
      catalogParameters(releases, root, { tier: 'core' }).examples
    ),
    {
      securityContact: 'mailto:security@example.com',
      projectName: 'My project'
    }
  )
})

test('keeps the root contract when a child requires or binds the same name', () => {
  const root = release('root', {
    parameters: { shared: { type: 'string', default: 'root value' } },
    dependencies: [dependency('part', { parameters: { shared: 'bound' } })]
  })
  const result = catalogParameters(
    [root, release('part', { parameters: { shared: required } })],
    root
  )
  assert.equal(result.examples.size, 0)
  assert.equal(result.parameters[0].default, 'root value')
})

test('rejects stale guidance and missing starter, foundation, or adopt guidance', () => {
  assert.throws(
    () => generatePackCatalog([], guidance, new Set()),
    /unknown public pack: starter-example/
  )
  for (const prefix of ['starter', 'foundation', 'adopt']) {
    assert.throws(
      () => generatePackCatalog([release(`${prefix}-example`)], {}, new Set()),
      new RegExp(`Missing when-to-use guidance for ${prefix}-example`)
    )
  }
})

test(
  'every starter and foundation install example passes Luna dry run',
  {
    skip: process.env.LUNA_CLI ? false : 'Set LUNA_CLI to a Luna executable'
  },
  (context) => {
    const luna = resolve(process.env.LUNA_CLI)
    const catalog = loadConfig().catalogFolder
    const workspace = mkdtempSync(join(tmpdir(), 'website-pack-examples-'))
    context.after(() => rmSync(workspace, { recursive: true, force: true }))
    cpSync(catalog, join(workspace, 'packs'), { recursive: true })
    const run = (...args) => {
      const result = spawnSync(luna, [...args, '--suppress-next-steps'], {
        cwd: workspace,
        encoding: 'utf8',
        input: '',
        timeout: 120_000,
        env: {
          ...process.env,
          LUNAPACK_USER_PROFILE: join(workspace, 'profile')
        }
      })
      if (result.error) throw result.error
      assert.equal(
        result.status,
        0,
        `luna ${args.join(' ')}:\n${result.stdout}${result.stderr}`
      )
    }
    run('init')
    run('sources', 'add', 'local', 'lunapack', 'packs')
    const releases = readCatalog(catalog).filter(({ draft }) => !draft)
    const usage = JSON.parse(
      readFileSync(
        new URL('../packs/when-to-use.json', import.meta.url),
        'utf8'
      )
    )
    const packs = generatePackCatalog(releases, usage, new Set()).filter(
      ({ type }) => type === 'starter' || type === 'foundation'
    )
    assert.ok(packs.length > 0)
    for (const pack of packs) {
      const flags = ['--dry-run', '--skip-parameters', '--scripts', 'skip']
      // Decode the displayed command into argv without invoking a shell with
      // manifest-derived text. Quoted values can contain spaces.
      const [executable, install, reference, ...options] =
        pack.installCommand.match(/[\w@.-]+="(?:\\.|[^"\\])*"|[^\s]+/g)
      assert.equal(executable, 'luna')
      const args = options.map((option) => {
        if (option === '-p') return option
        const equals = option.indexOf('=')
        return (
          option.slice(0, equals + 1) + JSON.parse(option.slice(equals + 1))
        )
      })
      run(install, reference, ...args, ...flags)

      const root = releases.find(
        ({ id, version }) => id === pack.id && version === pack.version
      )
      for (const tier of root.parameters.tier?.values ?? []) {
        if (tier === root.parameters.tier.default) continue
        const { examples } = catalogParameters(releases, root, { tier })
        run(...installArguments(pack, examples), '-p', `tier=${tier}`, ...flags)
      }
    }
  }
)
