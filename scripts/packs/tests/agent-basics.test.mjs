// Installs the two packs for coding agents and checks what they write:
//
// - agent-instructions adds its section to AGENTS.md, the import to CLAUDE.md,
//   and the pointer to .github/copilot-instructions.md. Existing content
//   stays, and the rules are in AGENTS.md only.
// - agent-mcp-config adds valid configuration files with the documented root
//   keys and no server, and keeps the servers of an existing file.
// - Both install together with the three foundations in two orders. The
//   installed Markdown passes the checks of the documentation foundation, for
//   new files and for files that had content before.
//
// Set LUNA_CLI to the Luna executable. The checks need PowerShell 7 (pwsh).
// Without them the tests are skipped locally and fail in CI. The test
// installs Node.js packages once.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  appendFileSync,
  cpSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

import { loadConfig } from '../generate-catalog.mjs'
import { latestReleases, readCatalog } from '../lib/catalog.mjs'

const testFolder = dirname(fileURLToPath(import.meta.url))
const catalogFolder = loadConfig().catalogFolder
const releases = readCatalog(catalogFolder)
const catalogCopy = '.catalog'
const luna = process.env.LUNA_CLI ? resolve(process.env.LUNA_CLI) : null
const hasPwsh =
  spawnSync('pwsh', ['-NoLogo', '-NoProfile', '-Command', 'exit 0'], {
    encoding: 'utf8'
  }).status === 0
const skip = !luna ? 'LUNA_CLI is not set' : false
const skipChecks = skip || (!hasPwsh ? 'pwsh is not installed' : false)
const minutes = 60_000
const lifecycle = ['--scripts', 'skip', '--skip-instructions']

const instructions = 'agent-instructions'
const mcpConfig = 'agent-mcp-config'
const agentsFile = 'AGENTS.md'
const claudeFile = 'CLAUDE.md'
const copilotFile = '.github/copilot-instructions.md'
const portableFile = '.mcp.json'
const vscodeFile = '.vscode/mcp.json'
const taskScripts = ['init.ps1', 'format.ps1', 'lint.ps1', 'test.ps1']

const temporaryFolders = []
after(() => {
  for (const folder of temporaryFolders) {
    rmSync(folder, { recursive: true, force: true, maxRetries: 5 })
  }
})

function run(folder, command, args, options = {}) {
  const result = spawnSync(command, args, {
    cwd: folder,
    encoding: 'utf8',
    env: { ...process.env, NO_COLOR: '1', ...options.env },
    shell: options.shell ?? false,
    timeout: 10 * minutes
  })
  if (result.error) {
    throw result.error
  }
  return {
    exitCode: result.status,
    output: `${result.stdout}${result.stderr}`
      .replace(/\u001b\[[0-9;]*m/g, '')
      .trim()
  }
}

function write(repository, path, content) {
  const target = join(repository, path)
  mkdirSync(dirname(target), { recursive: true })
  writeFileSync(target, content)
}

const read = (repository, path) => readFileSync(join(repository, path), 'utf8')
const json = (repository, path) => JSON.parse(read(repository, path))

// A folder with a Luna project and the catalog as its source. With "git" it
// is a Git repository as well, which the checks of the foundations need.
function createRepository({ existing = new Map(), withGit = false } = {}) {
  const root = mkdtempSync(join(tmpdir(), 'luna-agent-basics-'))
  temporaryFolders.push(root)
  const repository = join(root, 'repository')
  const profile = join(root, 'profile')
  mkdirSync(repository)
  mkdirSync(profile)
  if (withGit) {
    for (const args of [
      ['init', '--quiet', '--initial-branch', 'main'],
      ['config', 'core.autocrlf', 'false']
    ]) {
      const result = run(repository, 'git', args)
      assert.equal(result.exitCode, 0, result.output)
    }
    appendFileSync(
      join(repository, '.git', 'info', 'exclude'),
      `${catalogCopy}/\nlunapack.yml\nlunapack-lock.yml\n`
    )
  }
  // A local source must be inside the project.
  cpSync(catalogFolder, join(repository, catalogCopy), { recursive: true })
  for (const [path, content] of existing) {
    write(repository, path, content)
  }
  const runLuna = (...args) =>
    run(repository, luna, [...args, '--suppress-next-steps'], {
      env: { LUNAPACK_USER_PROFILE: profile }
    })
  for (const args of [
    ['init'],
    ['sources', 'add', 'local', 'catalog', catalogCopy]
  ]) {
    const result = runLuna(...args)
    assert.equal(result.exitCode, 0, result.output)
  }
  return { repository, runLuna }
}

const installArguments = (pack, parameters) => [
  'install',
  pack,
  ...lifecycle,
  ...parameters.flatMap((parameter) => ['--parameter', parameter])
]

function install(runLuna, pack, parameters = []) {
  const result = runLuna(...installArguments(pack, parameters))
  assert.equal(result.exitCode, 0, `Installing ${pack}:\n${result.output}`)
}

function uninstall(runLuna, pack) {
  const result = runLuna('uninstall', pack, ...lifecycle)
  assert.equal(result.exitCode, 0, `Uninstalling ${pack}:\n${result.output}`)
}

// The files of a repository that are not state of Luna, Git, or npm.
function snapshot(repository, folder = '') {
  const ignored = new Set([
    '.git',
    'node_modules',
    catalogCopy,
    'lunapack.yml',
    'lunapack-lock.yml',
    'package-lock.json'
  ])
  const files = new Map()
  for (const entry of readdirSync(join(repository, folder), {
    withFileTypes: true
  })) {
    const path = folder ? `${folder}/${entry.name}` : entry.name
    if (ignored.has(path)) {
      continue
    }
    if (entry.isDirectory()) {
      for (const [child, content] of snapshot(repository, path)) {
        files.set(child, content)
      }
    } else {
      files.set(path, read(repository, path))
    }
  }
  return files
}

// A second install must not change a file or the lock file, whatever its
// exit code.
function installAgainWithoutChange(repository, runLuna, pack, parameters = []) {
  const files = [...snapshot(repository)]
  const lock = read(repository, 'lunapack-lock.yml')
  runLuna(...installArguments(pack, parameters))
  assert.deepEqual([...snapshot(repository)], files)
  assert.equal(read(repository, 'lunapack-lock.yml'), lock)
}

// The lines of a Markdown file that an agent reads as text: not empty and
// not a comment.
const textLines = (content) =>
  content
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line !== '' && !/^<!--.*-->$/.test(line))

const count = (content, pattern) => content.split(pattern).length - 1
const headings = (content) =>
  content.split('\n').filter((line) => /^# /.test(line))

const markers = {
  [agentsFile]: 'Lunapack agent instructions',
  [claudeFile]: 'Lunapack agent instructions import',
  [copilotFile]: 'Lunapack agent instructions pointer'
}

function assertSection(content, path) {
  for (const edge of ['BEGIN', 'END']) {
    assert.equal(
      count(content, `<!-- ${edge} ${markers[path]} -->`),
      1,
      `${path} must have the ${edge} line of the section once.`
    )
  }
}

// CLAUDE.md has the import and nothing else, the Copilot file has one
// sentence that names AGENTS.md, and neither repeats a line of AGENTS.md.
function assertPointersOnly(files, { own = new Map() } = {}) {
  const rules = new Set(textLines(files.get(agentsFile)))
  assert.ok(rules.size > 10, 'AGENTS.md has no rules.')
  const added = (path) => {
    const before = new Set(textLines(own.get(path) ?? ''))
    return textLines(files.get(path)).filter((line) => !before.has(line))
  }
  if (files.has(claudeFile)) {
    assert.deepEqual(added(claudeFile), ['@AGENTS.md'])
  }
  if (files.has(copilotFile)) {
    const pointer = added(copilotFile)
    assert.equal(pointer.length, 2, pointer.join('\n'))
    assert.match(pointer.join(' '), /\[AGENTS\.md\]\(\.\.\/AGENTS\.md\)/)
  }
  for (const path of [claudeFile, copilotFile]) {
    if (files.has(path)) {
      for (const line of added(path)) {
        assert.ok(!rules.has(line), `${path} repeats "${line}".`)
      }
    }
  }
}

// What a repository has before the packs come: instructions with the section
// of another pack, notes for Claude Code, and instructions for Copilot.
const foreignSection = [
  '<!-- BEGIN Other pack rules -->',
  '',
  '## Other rules',
  '',
  'Rules that another pack added.',
  '',
  '<!-- END Other pack rules -->',
  ''
].join('\n')
const existingInstructions = () =>
  new Map([
    [
      agentsFile,
      `${readFileSync(join(testFolder, 'fixtures', 'existing', agentsFile), 'utf8').replaceAll('\r\n', '\n')}\n${foreignSection}`
    ],
    [claudeFile, '# Claude Code\n\nAnswer in short sentences.\n'],
    [copilotFile, '# Copilot\n\nAnswer in English.\n']
  ])

const portableServer = {
  mcpServers: {
    docs: {
      type: 'http',
      url: 'https://mcp.example.com/mcp',
      headers: { Authorization: 'Bearer ${DOCS_API_TOKEN}' }
    }
  }
}
const vscodeServer = {
  inputs: [
    {
      type: 'promptString',
      id: 'docs-token',
      description: 'Token of the documentation server',
      password: true
    }
  ],
  servers: {
    docs: {
      type: 'http',
      url: 'https://mcp.example.com/mcp',
      headers: { Authorization: 'Bearer ${input:docs-token}' }
    }
  }
}
// Four spaces, so that the test sees that only the layout changes.
const existingServers = () =>
  new Map([
    [portableFile, `${JSON.stringify(portableServer, null, 4)}\n`],
    [vscodeFile, `${JSON.stringify(vscodeServer, null, 4)}\n`]
  ])
const bothFormats = ['formats=portable', 'formats=vscode']

// Released packs, other than agent-instructions, that add a section to
// AGENTS.md. They take part in the test with the foundations.
const otherAgentsPacks = latestReleases(releases)
  .filter(
    (release) =>
      release.id !== instructions &&
      !release.draft &&
      release.directInstallable !== false &&
      release.managedFiles.some(
        (file) =>
          file.target === agentsFile && file.strategy?.method === 'section'
      )
  )
  .map((release) => release.id)

describe('requirements', () => {
  it('has the Luna CLI and PowerShell in CI', () => {
    if (process.env.CI) {
      assert.ok(luna, 'Set LUNA_CLI to the Luna executable.')
      assert.ok(hasPwsh, 'The agent basics test needs PowerShell 7 (pwsh).')
    }
  })

  it('has both packs in the catalog once, without a copy target', () => {
    for (const id of [instructions, mcpConfig]) {
      const found = releases.filter((release) => release.id === id)
      assert.equal(found.length, 1, `${id} must have exactly one release.`)
      for (const file of found[0].managedFiles) {
        assert.equal(file.strategy?.type, 'merge', `${id}: ${file.target}`)
      }
    }
  })
})

describe('agent-instructions', () => {
  it('installs into an empty repository and uninstalls', { skip }, () => {
    const { repository, runLuna } = createRepository()
    install(runLuna, instructions)
    const installed = snapshot(repository)
    assert.deepEqual(
      [...installed.keys()].sort(),
      [copilotFile, agentsFile, claudeFile].sort()
    )
    for (const path of installed.keys()) {
      assertSection(installed.get(path), path)
    }
    // The title is the first line that is not a comment.
    assert.equal(
      textLines(installed.get(agentsFile))[0],
      '# Agent instructions'
    )
    assert.deepEqual(headings(installed.get(agentsFile)), [
      '# Agent instructions'
    ])
    assert.doesNotMatch(installed.get(agentsFile), /\.ps1/)
    assert.doesNotMatch(installed.get(agentsFile), /\{\{|\}\}/)
    assertPointersOnly(installed)

    installAgainWithoutChange(repository, runLuna, instructions)

    uninstall(runLuna, instructions)
    // Luna keeps the file of a removed section, without the section.
    const removed = snapshot(repository)
    assert.deepEqual([...removed.keys()], [...installed.keys()])
    for (const [path, content] of removed) {
      assert.equal(content.trim(), '', `${path} still has pack content.`)
    }
    assert.doesNotMatch(read(repository, 'lunapack.yml'), /agent-instructions/)
  })

  it('keeps the content of files that are already there', { skip }, () => {
    const existing = existingInstructions()
    const { repository, runLuna } = createRepository({ existing })
    const before = snapshot(repository)
    const parameters = ['title=']
    install(runLuna, instructions, parameters)
    const installed = snapshot(repository)
    assert.deepEqual([...installed.keys()], [...before.keys()])
    for (const [path, content] of existing) {
      assert.ok(installed.get(path).startsWith(content), `${path} lost text.`)
      assertSection(installed.get(path), path)
    }
    // The section of the other pack is still there, and the file keeps its
    // one title.
    assert.ok(installed.get(agentsFile).includes(foreignSection))
    assert.deepEqual(headings(installed.get(agentsFile)), ['# Agents'])
    assertPointersOnly(installed, { own: existing })

    installAgainWithoutChange(repository, runLuna, instructions, parameters)

    uninstall(runLuna, instructions)
    assert.deepEqual([...snapshot(repository)], [...before])
  })

  // Every choice of the two pointer files and the task scripts, each with
  // one of the three kinds of title.
  const titles = [
    [[], '# Agent instructions'],
    [['title=Rules for agents'], '# Rules for agents'],
    [['title='], null]
  ]
  const choices = [true, false].flatMap((claudeImport) =>
    [true, false].flatMap((copilotPointer) =>
      [true, false].map((rootTasks) => ({
        claudeImport,
        copilotPointer,
        rootTasks
      }))
    )
  )
  it(
    'writes the chosen files for every parameter combination',
    { skip },
    () => {
      assert.equal(choices.length, 8)
      for (const [index, choice] of choices.entries()) {
        const [titleParameter, title] = titles[index % titles.length]
        const parameters = [
          ...titleParameter,
          ...Object.entries(choice).map(([name, value]) => `${name}=${value}`)
        ]
        const { repository, runLuna } = createRepository()
        install(runLuna, instructions, parameters)
        const installed = snapshot(repository)
        const label = parameters.join(' ')

        assert.equal(installed.has(claudeFile), choice.claudeImport, label)
        assert.equal(installed.has(copilotFile), choice.copilotPointer, label)
        const agents = installed.get(agentsFile)
        assertSection(agents, agentsFile)
        assert.deepEqual(headings(agents), title ? [title] : [], label)
        assert.doesNotMatch(agents, /\{\{|\}\}/, label)
        assert.doesNotMatch(agents, /\n\n\n/, `${label}: two empty lines.`)
        assertPointersOnly(installed)

        // AGENTS.md names the task scripts only when the pack installs them.
        for (const script of taskScripts) {
          assert.equal(installed.has(script), choice.rootTasks, label)
          assert.equal(agents.includes(`./${script}`), choice.rootTasks, label)
        }
        assert.equal(/README\.md/.test(agents), !choice.rootTasks, label)
      }
    }
  )

  it(
    'stops the uninstall when AGENTS.md has rules of the project',
    { skip },
    () => {
      const { repository, runLuna } = createRepository()
      install(runLuna, instructions)
      appendFileSync(
        join(repository, agentsFile),
        '\n## Our rules\n\nUse the terms of the glossary.\n'
      )
      const edited = snapshot(repository)
      const result = runLuna('uninstall', instructions, ...lifecycle)
      assert.notEqual(result.exitCode, 0, result.output)
      assert.match(result.output, /Managed target 'AGENTS\.md' has changed/)
      assert.deepEqual([...snapshot(repository)], [...edited])
    }
  )
})

describe('agent-mcp-config', () => {
  const emptyFiles = {
    [portableFile]: { mcpServers: {} },
    [vscodeFile]: { servers: {} }
  }

  it('installs into an empty repository and uninstalls', { skip }, () => {
    const { repository, runLuna } = createRepository()
    install(runLuna, mcpConfig)
    const installed = snapshot(repository)
    assert.deepEqual([...installed.keys()], [portableFile])
    assert.equal(installed.get(portableFile), '{\n  "mcpServers": {}\n}\n')

    installAgainWithoutChange(repository, runLuna, mcpConfig)

    // The file is the list of servers of the project, so it stays.
    uninstall(runLuna, mcpConfig)
    assert.deepEqual([...snapshot(repository)], [...installed])
    assert.doesNotMatch(read(repository, 'lunapack.yml'), /agent-mcp-config/)
  })

  it(
    'writes valid files with the documented root key for every choice',
    { skip },
    () => {
      for (const [parameters, files] of [
        [[], [portableFile]],
        [['formats=portable'], [portableFile]],
        [['formats=vscode'], [vscodeFile]],
        [bothFormats, [portableFile, vscodeFile]]
      ]) {
        const { repository, runLuna } = createRepository()
        install(runLuna, mcpConfig, parameters)
        const label = parameters.join(' ') || 'default'
        assert.deepEqual([...snapshot(repository).keys()], files, label)
        for (const path of files) {
          // No server, so no command that runs and no value that could be a
          // secret.
          assert.deepEqual(json(repository, path), emptyFiles[path], label)
        }
      }
    }
  )

  it('keeps the servers of files that are already there', { skip }, () => {
    const existing = existingServers()
    const { repository, runLuna } = createRepository({ existing })
    install(runLuna, mcpConfig, bothFormats)
    assert.deepEqual(json(repository, portableFile), portableServer)
    assert.deepEqual(json(repository, vscodeFile), vscodeServer)
    // Luna writes the file again, with two spaces.
    assert.match(read(repository, portableFile), /^\{\r?\n {2}"mcpServers"/)

    installAgainWithoutChange(repository, runLuna, mcpConfig, bothFormats)

    // A server that is added after the install does not stop the uninstall.
    const withSecond = structuredClone(portableServer)
    withSecond.mcpServers.search = {
      type: 'stdio',
      command: 'npx',
      args: ['-y', '@example/search-server@1.4.2'],
      env: { SEARCH_API_KEY: '${SEARCH_API_KEY}' }
    }
    write(repository, portableFile, `${JSON.stringify(withSecond, null, 2)}\n`)
    uninstall(runLuna, mcpConfig)
    assert.deepEqual(json(repository, portableFile), withSecond)
    assert.deepEqual(json(repository, vscodeFile), vscodeServer)
  })

  it('adds the root key to a file that has other keys only', { skip }, () => {
    const existing = new Map([[vscodeFile, '{ "inputs": [] }\n']])
    const { repository, runLuna } = createRepository({ existing })
    install(runLuna, mcpConfig, ['formats=vscode'])
    assert.deepEqual(json(repository, vscodeFile), { inputs: [], servers: {} })
  })

  it('stops on a file with a comment and changes nothing', { skip }, () => {
    const existing = new Map([
      [portableFile, `${JSON.stringify(portableServer, null, 4)}\n`],
      [vscodeFile, '{\n  // The servers of the team.\n  "servers": {}\n}\n']
    ])
    const { repository, runLuna } = createRepository({ existing })
    const before = snapshot(repository)
    const result = runLuna(...installArguments(mcpConfig, bothFormats))
    assert.notEqual(result.exitCode, 0, result.output)
    assert.match(result.output, /JSON merge requires valid UTF-8 JSON/)
    assert.deepEqual([...snapshot(repository)], [...before])
  })
})

describe('both packs with the three foundations', () => {
  const foundations = [
    ['foundation-repository', []],
    ['foundation-documentation', []],
    ['foundation-security', ['securityContact=mailto:security@example.com']]
  ]
  // The first foundation names the project, because every foundation brings
  // the README pack.
  function installFoundations(runLuna, order) {
    for (const [index, [id, parameters]] of order.entries()) {
      install(runLuna, id, [
        'tier=core',
        ...parameters,
        ...(index === 0 ? ['projectName=Fixture'] : [])
      ])
    }
  }
  const pwsh = (repository, script) =>
    run(repository, 'pwsh', [
      '-NoLogo',
      '-NoProfile',
      '-File',
      join(repository, script)
    ])

  it(
    'install in two orders, pass the checks, and uninstall',
    { skip: skipChecks },
    () => {
      // First order: the two packs, then the foundations. All files are new.
      const first = createRepository({ withGit: true })
      install(first.runLuna, instructions)
      install(first.runLuna, mcpConfig, bothFormats)
      const alone = snapshot(first.repository)
      installFoundations(first.runLuna, [...foundations].reverse())
      for (const id of otherAgentsPacks) {
        install(first.runLuna, id)
      }
      const firstInstalled = snapshot(first.repository)
      for (const path of [agentsFile, claudeFile, copilotFile]) {
        assertSection(firstInstalled.get(path), path)
      }
      assertPointersOnly(firstInstalled)
      for (const path of [portableFile, vscodeFile]) {
        assert.equal(firstInstalled.get(path), alone.get(path), path)
      }
      const readme = firstInstalled.get('README.md')
      assert.match(readme, /^# Fixture$/m)
      assert.match(readme, /<!-- BEGIN Lunapack repository tasks -->/)
      assert.match(readme, /<!-- BEGIN Lunapack repository overview -->/)

      // Second order: the foundations, then the two packs, in a repository
      // that has instructions and a server.
      const existing = new Map([
        ...existingInstructions(),
        ...existingServers()
      ])
      const second = createRepository({ existing, withGit: true })
      installFoundations(second.runLuna, foundations)
      for (const id of otherAgentsPacks) {
        install(second.runLuna, id)
      }
      const withoutPacks = snapshot(second.repository)
      install(second.runLuna, mcpConfig, bothFormats)
      // The task scripts are there, so AGENTS.md names them.
      install(second.runLuna, instructions, ['title=', 'rootTasks=true'])
      const secondInstalled = snapshot(second.repository)
      assert.match(secondInstalled.get(agentsFile), /`\.\/lint\.ps1`/)
      for (const path of [agentsFile, claudeFile, copilotFile]) {
        assertSection(secondInstalled.get(path), path)
        assert.ok(secondInstalled.get(path).startsWith(existing.get(path)))
      }
      assert.ok(secondInstalled.get(agentsFile).includes(foreignSection))
      assertPointersOnly(secondInstalled, { own: existing })
      assert.deepEqual(json(second.repository, portableFile), portableServer)
      assert.deepEqual(json(second.repository, vscodeFile), vscodeServer)
      // Every file and section of another pack is as it was.
      for (const [path, content] of withoutPacks) {
        if (!existing.has(path)) {
          assert.equal(secondInstalled.get(path), content, path)
        }
      }

      // The checks of the documentation foundation accept the new files, and
      // the files of the second order, which had content before. On Windows,
      // npm is a command file that only a shell can start.
      let result = run(
        first.repository,
        'npm install --no-audit --no-fund',
        [],
        {
          shell: true
        }
      )
      assert.equal(result.exitCode, 0, result.output)
      result = pwsh(first.repository, 'lint.ps1')
      assert.equal(result.exitCode, 0, result.output)
      assert.match(result.output, /lint: 3 step\(s\) succeeded/)
      for (const path of [agentsFile, claudeFile, copilotFile]) {
        write(
          first.repository,
          `had-content/${path}`,
          secondInstalled.get(path)
        )
      }
      result = pwsh(first.repository, 'lint.ps1')
      assert.equal(result.exitCode, 0, result.output)
      rmSync(join(first.repository, 'had-content'), { recursive: true })
      // The checks read the files that they pass: a misspelled word in the
      // Copilot file fails.
      const pointer = read(first.repository, copilotFile)
      write(first.repository, copilotFile, `${pointer}\nA mispeled word.\n`)
      result = pwsh(first.repository, 'lint.ps1')
      assert.equal(result.exitCode, 1, result.output)
      assert.match(result.output, /copilot-instructions\.md.*mispeled/)
      write(first.repository, copilotFile, pointer)

      // Without the two packs, the foundations have what they had.
      uninstall(first.runLuna, instructions)
      uninstall(first.runLuna, mcpConfig)
      const firstRemoved = snapshot(first.repository)
      for (const path of [agentsFile, claudeFile, copilotFile]) {
        assert.equal(firstRemoved.get(path).trim(), '', path)
      }
      for (const [path, content] of firstInstalled) {
        if (!markers[path]) {
          assert.equal(firstRemoved.get(path), content, path)
        }
      }

      // The foundations still reach the task scripts that AGENTS.md named.
      uninstall(second.runLuna, instructions)
      for (const script of taskScripts) {
        assert.ok(existsSync(join(second.repository, script)), script)
      }
      uninstall(second.runLuna, mcpConfig)
      const secondRemoved = snapshot(second.repository)
      assert.deepEqual([...secondRemoved.keys()], [...withoutPacks.keys()])
      for (const [path, content] of withoutPacks) {
        if (path === portableFile || path === vscodeFile) {
          assert.deepEqual(
            JSON.parse(secondRemoved.get(path)),
            JSON.parse(content)
          )
        } else {
          assert.equal(secondRemoved.get(path), content, path)
        }
      }
    }
  )
})
