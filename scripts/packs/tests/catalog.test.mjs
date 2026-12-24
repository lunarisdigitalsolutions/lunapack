// Tests the manifest reader and the catalog generator. They need no Luna CLI.

import assert from 'node:assert/strict'
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { after, describe, it } from 'node:test'

import { loadConfig, renderCatalog } from '../generate-catalog.mjs'
import {
  compareVersions,
  familyOf,
  latestReleases,
  readCatalog,
  resolveGraph
} from '../lib/catalog.mjs'
import { parseYaml, YamlSubsetError } from '../lib/yaml-subset.mjs'

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true })
  }
})

function createCatalog(manifests) {
  const folder = mkdtempSync(join(tmpdir(), 'luna-catalog-'))
  temporaryFolders.push(folder)
  for (const [path, content] of Object.entries(manifests)) {
    mkdirSync(join(folder, path), { recursive: true })
    writeFileSync(join(folder, path, 'pack.yml'), content)
  }
  return folder
}

const sampleCatalog = {
  'husky/1.0.0': 'id: husky\nversion: 1.0.0\ndescription: Add Husky.\n',
  'repository-editorconfig/1.0.0': [
    'id: repository-editorconfig',
    'version: 1.0.0',
    'replaces:',
    '  - editorconfig-baseline',
    'description: "Share editor settings: indentation | line endings."',
    'managedFiles:',
    '  - source: fragments/base.editorconfig',
    '    target: .editorconfig',
    '    strategy:',
    '      type: merge',
    '      method: section',
    ''
  ].join('\n'),
  'lint-staged-css/1.0.0': [
    'id: lint-staged-css',
    'version: 1.0.0',
    'description: Format staged CSS files.',
    'directInstallable: false',
    'tags: [lint-staged, css]',
    'packs:',
    '  - id: husky',
    '    version: 1.0.0',
    ''
  ].join('\n'),
  'foundation-web-quality/1.0.0': [
    'id: foundation-web-quality',
    'version: 1.0.0',
    'description: Old release.',
    'packs:',
    '  - id: lint-staged-css',
    '    version: 1.0.0',
    ''
  ].join('\n'),
  'foundation-web-quality/1.10.0': [
    'id: foundation-web-quality',
    'version: 1.10.0',
    'description: Set up web quality checks.',
    'packs:',
    '  - id: lint-staged-css',
    '    version: 1.0.0',
    '  - id: repository-prettier-config',
    '    version: 1.0.0',
    ''
  ].join('\n')
}

const sampleConfig = {
  title: 'Sample catalog',
  introduction: [],
  externalCatalog: {
    name: 'public',
    label: 'public catalog',
    url: 'https://example.com/CATALOG.md'
  }
}

describe('parseYaml', () => {
  it('reads the constructs that pack manifests use', () => {
    const value = parseYaml(
      [
        '# comment',
        'id: example # trailing comment',
        'version: 1.0.0',
        "quoted: 'it''s #1'",
        'double: "a: b"',
        'flag: false',
        'count: 3',
        'tags: [one, "two, three"]',
        'empty:',
        'packs:',
        '  - id: first',
        '    version: 1.0.0',
        '  - id: second',
        'sameIndent:',
        '- plain',
        'nested:',
        '  strategy:',
        '    type: merge',
        ''
      ].join('\n')
    )
    assert.deepEqual(value, {
      id: 'example',
      version: '1.0.0',
      quoted: "it's #1",
      double: 'a: b',
      flag: false,
      count: 3,
      tags: ['one', 'two, three'],
      empty: null,
      packs: [{ id: 'first', version: '1.0.0' }, { id: 'second' }],
      sameIndent: ['plain'],
      nested: { strategy: { type: 'merge' } }
    })
  })

  it('rejects YAML it does not support', () => {
    for (const text of [
      'description: |\n  block scalar\n',
      'anchor: &name value\n',
      'map: { a: 1 }\n',
      'id: one\nid: two\n',
      'key: value\n    stray: indentation\n'
    ]) {
      assert.throws(() => parseYaml(text), YamlSubsetError, text)
    }
  })
})

describe('catalog', () => {
  it('orders versions as Semantic Versioning does', () => {
    assert.ok(compareVersions('1.10.0', '1.9.0') > 0)
    assert.ok(compareVersions('1.0.0', '1.0.0-beta') > 0)
    assert.equal(compareVersions('2.0.0', '2.0.0'), 0)
  })

  it('assigns the longest matching family', () => {
    assert.equal(familyOf('azure-devops-pipeline-setup'), 'azure-devops')
    assert.equal(familyOf('azure-bicep-sql'), 'azure')
    assert.equal(familyOf('husky'), 'husky')
    assert.equal(familyOf('lint-staged-css'), 'lint-staged')
    assert.equal(familyOf('unknown-pack'), null)
  })

  it('reads releases, strategies and dependencies', () => {
    const releases = readCatalog(createCatalog(sampleCatalog))
    assert.deepEqual(
      releases.map((release) => `${release.id}@${release.version}`),
      [
        'foundation-web-quality@1.0.0',
        'foundation-web-quality@1.10.0',
        'husky@1.0.0',
        'lint-staged-css@1.0.0',
        'repository-editorconfig@1.0.0'
      ]
    )
    const latest = latestReleases(releases)
    assert.equal(latest[0].version, '1.10.0')
    assert.equal(latest[2].directInstallable, false)
    assert.deepEqual(latest[3].managedFiles[0].strategy, {
      type: 'merge',
      method: 'section'
    })
    assert.deepEqual(
      resolveGraph(releases, latest[0]).map((release) => release.id),
      ['foundation-web-quality', 'lint-staged-css', 'husky']
    )
  })

  it('rejects a release outside {id}/{version}', () => {
    const folder = createCatalog({
      'tooling/husky/1.0.0': 'id: husky\nversion: 1.0.0\n'
    })
    assert.throws(() => readCatalog(folder), /must live at husky\/1\.0\.0/)
  })
})

describe('renderCatalog', () => {
  const releases = readCatalog(createCatalog(sampleCatalog))
  const output = renderCatalog(releases, sampleConfig)

  it('is deterministic', () => {
    const again = readCatalog(createCatalog(sampleCatalog))
    assert.equal(renderCatalog(again, sampleConfig), output)
  })

  it('lists composites first, then parts by family, then renames', () => {
    const headings = output.split('\n').filter((line) => line.startsWith('#'))
    assert.deepEqual(headings, [
      '# Sample catalog',
      '## Composites',
      '### Starter composites',
      '### Foundation composites',
      '### Adopt composites',
      '### Other composites',
      '## Parts',
      '### Family `repository`',
      '### Family `husky`',
      '## Renamed packs'
    ])
  })

  it('shows the latest version, the role, the flag and the dependencies', () => {
    const row = output
      .split('\n')
      .find((line) => line.startsWith('| `foundation-web-quality`'))
    const cells = row
      .split(' | ')
      .map((value) => value.replace(/^\|\s*|\s*\|$/g, '').trim())
    assert.deepEqual(cells, [
      '`foundation-web-quality`',
      '1.10.0',
      'Set up web quality checks.',
      'Composite',
      'Yes',
      '`lint-staged-css@1.0.0`, `repository-prettier-config@1.0.0` (public)'
    ])
    assert.match(
      output,
      /\| `lint-staged-css` +\| 1\.0\.0 +\|[^\n]*\| Composite +\| No +\|/
    )
    assert.match(output, /indentation \\\| line endings/)
  })

  it('lists old IDs with their redirect target', () => {
    assert.match(
      output,
      /\| `editorconfig-baseline` \| `repository-editorconfig` \| 1\.0\.0 +\|/
    )
  })

  it('rejects an unknown dependency without an external catalog', () => {
    assert.throws(
      () => renderCatalog(releases, { ...sampleConfig, externalCatalog: null }),
      /repository-prettier-config@1\.0\.0/
    )
  })
})

describe('CATALOG.md', () => {
  it('matches the pack manifests', async () => {
    const { readFileSync } = await import('node:fs')
    const config = loadConfig()
    const expected = renderCatalog(readCatalog(config.catalogFolder), config)
    const actual = readFileSync(config.outputPath, 'utf8').replaceAll(
      '\r\n',
      '\n'
    )
    assert.equal(
      actual,
      expected,
      'CATALOG.md is out of date. Run "node scripts/packs/generate-catalog.mjs".'
    )
  })
})
