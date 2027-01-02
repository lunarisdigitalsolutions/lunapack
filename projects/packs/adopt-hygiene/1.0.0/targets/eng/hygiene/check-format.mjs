import { execFileSync, spawnSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { existsSync, lstatSync, readFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { dirname, isAbsolute, relative, resolve, sep } from 'node:path'
import { parseArgs } from 'node:util'
import { fileURLToPath } from 'node:url'

const root = resolve(fileURLToPath(new URL('../..', import.meta.url)))
const mode = '{{ mode }}'
const modes = ['report', 'changed-files', 'no-regression', 'strict']
const hookProbeStatus = 47
const ignoreFiles = ['.gitignore', '.prettierignore']
const configFiles = [
  '.editorconfig',
  'package.json',
  'package.yaml',
  '.prettierrc',
  ...['json', 'yml', 'yaml', 'json5', 'toml'].map(
    (extension) => `.prettierrc.${extension}`
  ),
  ...['js', 'ts', 'mjs', 'mts', 'cjs', 'cts'].flatMap((extension) => [
    `.prettierrc.${extension}`,
    `prettier.config.${extension}`
  ])
]

function git(args, encoding = 'utf8') {
  return execFileSync('git', args, {
    cwd: root,
    encoding,
    maxBuffer: 64 * 1024 * 1024
  })
}

function resolveBase(ref) {
  const result = spawnSync(
    'git',
    [
      'rev-parse',
      '--verify',
      '--quiet',
      '--end-of-options',
      `${ref ?? 'HEAD'}^{commit}`
    ],
    { cwd: root, encoding: 'utf8' }
  )
  if (result.error) throw result.error
  if (result.status === 0) return result.stdout.trim()
  // An initial commit has no comparison tree; all its files are new.
  if (ref === undefined && result.status === 1) return null
  throw new Error(
    `Could not resolve base commit ${JSON.stringify(ref ?? 'HEAD')}.`
  )
}

function filesFromGit(output, fromIndex) {
  const files = new Map()
  for (const entry of output.split('\0').filter(Boolean)) {
    const tab = entry.indexOf('\t')
    const path = entry.slice(tab + 1)
    const [fileMode, kindOrId, stageOrId] = entry.slice(0, tab).split(' ')
    if (fromIndex && stageOrId !== '0') {
      throw new Error(
        `Resolve the index conflict in ${JSON.stringify(path)} first.`
      )
    }
    files.set(path, {
      objectId: fromIndex ? kindOrId : stageOrId,
      regular: fileMode === '100644' || fileMode === '100755'
    })
  }
  return files
}

function loadPrettier(selectedMode) {
  const manifest = resolve(root, 'package.json')
  if (
    !existsSync(manifest) ||
    !existsSync(resolve(root, 'node_modules/prettier/package.json'))
  ) {
    const message =
      'Install Prettier from a package.json at the Git repository root (root node_modules/prettier is required).'
    if (selectedMode !== 'report') throw new Error(message)
    console.warn(`Formatting report skipped: ${message}`)
    return null
  }
  return createRequire(manifest)('prettier')
}

function ruleFileStatus(filepath) {
  return lstatSync(filepath, { throwIfNoEntry: false })
}

function assertIndexRule(staged, filepath) {
  const path = relative(root, filepath).split(sep).join('/')
  const entry = staged.get(path)
  const status = ruleFileStatus(filepath)
  if (!entry && !status) return
  if (entry?.regular && status?.isFile()) {
    const blob = git(['cat-file', 'blob', entry.objectId], 'latin1')
    // A Git checkout may expand LF to CRLF on Windows.
    const contents = readFileSync(filepath, 'latin1').replaceAll('\r\n', '\n')
    if (contents === blob.replaceAll('\r\n', '\n')) return
  }
  throw new Error(
    `Formatter rule ${JSON.stringify(path)} must be a regular file matching the Git index. Stage, restore, or remove the local rule before enforcing formatting.`
  )
}

function assertIndexRules(staged, paths) {
  const directories = new Set([root])
  for (const path of paths) {
    for (
      let directory = dirname(resolve(root, path));
      !directories.has(directory);
      directory = dirname(directory)
    ) {
      directories.add(directory)
    }
  }
  for (const directory of directories) {
    if (ruleFileStatus(directory)?.isSymbolicLink()) {
      throw new Error(
        `Formatter rules cannot be resolved through symbolic link ${JSON.stringify(relative(root, directory))}.`
      )
    }
    const names =
      directory === root ? [...configFiles, ...ignoreFiles] : configFiles
    for (const name of names) assertIndexRule(staged, resolve(directory, name))
  }
}

function verifyHook() {
  const token = randomUUID()
  const result = spawnSync('git', ['hook', 'run', 'pre-commit'], {
    cwd: root,
    encoding: 'utf8',
    env: { ...process.env, LUNA_HYGIENE_HOOK_PROBE: token }
  })
  if (result.error) throw result.error
  if (result.stdout) process.stdout.write(result.stdout)
  if (result.stderr) process.stderr.write(result.stderr)
  // Git can forward a hook's stdout to stderr.
  const output = `${result.stdout}\n${result.stderr}`
  if (
    result.status !== hookProbeStatus ||
    !output.split(/\r?\n/).includes(token)
  ) {
    throw new Error(
      'The configured pre-commit hook did not propagate the formatting check failure. Move the entire marked adopt-hygiene section before commands that can exit early, or wire the check into your existing dispatcher, then verify again.'
    )
  }
  console.log('Verified that the configured pre-commit hook blocks a failure.')
}

async function formatOptions(prettier, path, enforcing) {
  const filepath = resolve(root, path)
  if (enforcing) {
    const configFile = await prettier.resolveConfigFile(filepath)
    if (configFile) {
      const configPath = relative(root, configFile)
      if (isAbsolute(configPath) || configPath.startsWith(`..${sep}`)) {
        throw new Error('Prettier configuration must be inside the repository.')
      }
    }
  }
  const config = await prettier.resolveConfig(filepath, { editorconfig: true })
  const info = await prettier.getFileInfo(filepath, {
    ignorePath: ignoreFiles.map((file) => resolve(root, file)),
    plugins: config?.plugins,
    resolveConfig: false
  })
  if (info.ignored || (!info.inferredParser && !config?.parser)) return null
  return { ...config, filepath }
}

async function isFormatted(prettier, objectId, options) {
  const contents = git(['cat-file', 'blob', objectId])
  try {
    return await prettier.check(contents, options)
  } catch (error) {
    // A parse error is a finding; a broken tool or configuration is an error.
    if (error instanceof SyntaxError && error.loc) return false
    throw error
  }
}

async function main() {
  const { values } = parseArgs({
    options: {
      mode: { type: 'string' },
      base: { type: 'string' },
      hook: { type: 'boolean' },
      'verify-hook': { type: 'boolean' }
    }
  })
  if (values['verify-hook']) {
    verifyHook()
    return
  }
  if (values.hook && process.env.LUNA_HYGIENE_HOOK_PROBE) {
    console.log(process.env.LUNA_HYGIENE_HOOK_PROBE)
    process.exitCode = hookProbeStatus
    return
  }
  const selectedMode = values.mode ?? mode
  if (!modes.includes(selectedMode)) {
    throw new Error(
      `Unknown rollout mode ${JSON.stringify(selectedMode)}. Use ${modes.join(', ')}.`
    )
  }
  const compare =
    selectedMode === 'changed-files' ||
    selectedMode === 'no-regression' ||
    (selectedMode === 'report' && values.hook)
  const base = compare
    ? resolveBase(values.base ?? process.env.LUNA_HYGIENE_BASE)
    : null
  const prettier = loadPrettier(selectedMode)
  if (!prettier) return

  const before = base
    ? filesFromGit(git(['ls-tree', '-r', '-z', base]), false)
    : new Map()
  const staged = filesFromGit(git(['ls-files', '--stage', '-z']), true)
  const candidates = [...staged].filter(
    ([path, entry]) =>
      entry.regular &&
      (!compare || entry.objectId !== before.get(path)?.objectId)
  )
  const enforcing = selectedMode !== 'report'
  if (enforcing) assertIndexRules(staged, candidates.map(([path]) => path))
  let findings = 0
  let regressions = 0

  for (const [path, { objectId }] of candidates) {
    const oldEntry = before.get(path)
    const options = await formatOptions(prettier, path, enforcing)
    if (!options || (await isFormatted(prettier, objectId, options))) continue

    const existing =
      selectedMode === 'no-regression' &&
      oldEntry?.regular &&
      !(await isFormatted(prettier, oldEntry.objectId, options))
    if (!existing) regressions++
    findings++
    console.log(
      `${existing ? 'Existing formatting debt' : 'Needs formatting'}: ${JSON.stringify(path)}`
    )
  }

  console.log(`Formatting (${selectedMode}): ${findings} finding(s).`)
  if (selectedMode !== 'report' && regressions > 0) process.exitCode = 1
}

main().catch((error) => {
  console.error(`Formatting check could not run: ${error.message}`)
  process.exitCode = 2
})
