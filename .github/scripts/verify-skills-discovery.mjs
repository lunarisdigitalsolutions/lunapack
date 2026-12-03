#!/usr/bin/env node

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  existsSync,
  lstatSync,
  mkdtempSync,
  readFileSync,
  readdirSync,
  rmSync
} from 'node:fs'
import { createRequire } from 'node:module'
import { tmpdir } from 'node:os'
import { dirname, isAbsolute, join, relative, resolve, sep } from 'node:path'
import { fileURLToPath } from 'node:url'

const repositoryRoot = resolve(
  dirname(fileURLToPath(import.meta.url)),
  '..',
  '..'
)
const require = createRequire(import.meta.url)
const skillsPackagePath = require.resolve('skills/package.json')
const skillsPackage = JSON.parse(readFileSync(skillsPackagePath, 'utf8'))

assert.equal(
  skillsPackage.version,
  '1.9.0',
  'The discovery smoke test must use the reviewed Skills CLI version'
)
assert.equal(
  typeof skillsPackage.bin?.skills,
  'string',
  'The installed Skills CLI package must expose the skills entrypoint'
)

const skillsCliPath = join(dirname(skillsPackagePath), skillsPackage.bin.skills)
assert.ok(
  existsSync(skillsCliPath),
  'The installed Skills CLI entrypoint is missing'
)

const manifestPath = join(repositoryRoot, 'skills.sh.json')
const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'))

assert.equal(
  manifest.$schema,
  'https://skills.sh/schemas/skills.sh.schema.json',
  'skills.sh.json must declare the Skills CLI schema'
)
assert.ok(
  Array.isArray(manifest.paths) && manifest.paths.length > 0,
  'skills.sh.json must expose at least one skill container'
)
assert.equal(
  new Set(manifest.paths).size,
  manifest.paths.length,
  'skills.sh.json must not contain duplicate containers'
)

const containers = manifest.paths.map((configuredPath) => {
  assert.equal(
    typeof configuredPath,
    'string',
    'Every skills.sh.json path must be a string'
  )
  assert.ok(
    configuredPath.startsWith('./') && !configuredPath.includes('\\'),
    `Skill container must use a repository-relative POSIX path: ${configuredPath}`
  )
  assert.ok(
    !isAbsolute(configuredPath),
    `Skill container is absolute: ${configuredPath}`
  )

  const container = resolve(repositoryRoot, configuredPath)
  const repositoryRelative = relative(repositoryRoot, container)
  assert.ok(
    repositoryRelative !== '..' &&
      !repositoryRelative.startsWith(`..${sep}`) &&
      !isAbsolute(repositoryRelative),
    `Skill container escapes the repository: ${configuredPath}`
  )
  assert.ok(
    existsSync(container) && lstatSync(container).isDirectory(),
    `Skill container does not exist: ${configuredPath}`
  )

  return container
})

const exposedCanonicalSkills = containers
  .map((container) => join(container, 'luna-cli'))
  .filter(
    (candidate) => existsSync(candidate) && lstatSync(candidate).isDirectory()
  )
assert.equal(
  exposedCanonicalSkills.length,
  1,
  'skills.sh.json must expose exactly one canonical luna-cli skill'
)
const [canonicalSkill] = exposedCanonicalSkills

const canonicalSkillText = readFileSync(
  join(canonicalSkill, 'SKILL.md'),
  'utf8'
)
const frontmatter = canonicalSkillText.match(
  /^---\r?\n([\s\S]*?)\r?\n---(?:\r?\n|$)/
)
assert.ok(frontmatter, 'The canonical SKILL.md must have YAML frontmatter')
assert.match(
  frontmatter[1],
  /^name:\s*luna-cli\s*$/m,
  'The discovered SKILL.md must declare name: luna-cli'
)
assert.match(
  frontmatter[1],
  /^description:\s*\S.+$/m,
  'The discovered SKILL.md must declare a description'
)
assert.match(
  frontmatter[1],
  /^license:\s*MIT\s*$/m,
  'The discovered SKILL.md must declare license: MIT'
)
assert.ok(
  existsSync(join(canonicalSkill, 'LICENSE.md')),
  'The canonical luna-cli skill must include LICENSE.md'
)

function listEntries(directory, prefix = '') {
  const entries = []

  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    const path = prefix ? `${prefix}/${entry.name}` : entry.name
    if (entry.isDirectory()) {
      entries.push(`${path}/`)
      entries.push(...listEntries(join(directory, entry.name), path))
    } else {
      assert.ok(
        entry.isFile(),
        `Canonical skill contains an unsupported non-file entry: ${path}`
      )
      entries.push(path)
    }
  }

  return entries.sort()
}

const testProject = mkdtempSync(join(tmpdir(), 'lunapack-skill-discovery-'))

try {
  const installation = spawnSync(
    process.execPath,
    [
      skillsCliPath,
      'add',
      repositoryRoot,
      '--skill',
      'luna-cli',
      '--agent',
      'opencode',
      '--copy',
      '--yes',
      '--json'
    ],
    {
      cwd: testProject,
      encoding: 'utf8',
      env: { ...process.env, CI: 'true', NO_COLOR: '1' },
      maxBuffer: 10 * 1024 * 1024
    }
  )

  if (installation.error) {
    throw installation.error
  }
  assert.equal(
    installation.status,
    0,
    `Skills CLI failed to install luna-cli.\n${installation.stdout}\n${installation.stderr}`
  )

  const installedSkill = join(testProject, '.agents', 'skills', 'luna-cli')
  assert.deepEqual(
    listEntries(installedSkill),
    listEntries(canonicalSkill),
    'Installed skill must contain exactly the canonical skill entries'
  )

  for (const entry of listEntries(canonicalSkill)) {
    if (entry.endsWith('/')) continue
    assert.equal(
      readFileSync(join(installedSkill, ...entry.split('/'))).compare(
        readFileSync(join(canonicalSkill, ...entry.split('/')))
      ),
      0,
      `Installed skill differs from canonical bytes: ${entry}`
    )
  }

  const lock = JSON.parse(
    readFileSync(join(testProject, 'skills-lock.json'), 'utf8')
  )
  assert.ok(lock.skills?.['luna-cli'], 'skills-lock.json must record luna-cli')
  assert.equal(
    lock.skills['luna-cli'].installMode,
    'copy',
    'Discovery smoke test must verify copied canonical bytes'
  )

  console.log(
    'Verified skills.sh.json discovery and byte-identical luna-cli install.'
  )
} finally {
  rmSync(testProject, { force: true, recursive: true })
}
