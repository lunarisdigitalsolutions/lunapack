import { execFileSync, spawnSync } from 'node:child_process'
import { resolve } from 'node:path'
import { parseArgs } from 'node:util'
import { fileURLToPath } from 'node:url'

const root = fileURLToPath(new URL('../..', import.meta.url))
const mode = '{{ mode }}'
const modes = ['report', 'changed-files', 'no-regression', 'strict']

function git(args) {
  return execFileSync('git', args, {
    cwd: root,
    encoding: 'utf8',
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
    // Ignore symbolic links, submodules, and sparse directory entries.
    if (fileMode === '100644' || fileMode === '100755') {
      files.set(path, fromIndex ? kindOrId : stageOrId)
    }
  }
  return files
}

async function loadPrettier(selectedMode) {
  try {
    return await import('prettier')
  } catch (error) {
    if (
      error.code !== 'ERR_MODULE_NOT_FOUND' ||
      !error.message.includes("package 'prettier'")
    ) {
      throw error
    }
    const message =
      'Install the repository’s Prettier dependency to run the formatting check.'
    if (selectedMode !== 'report') throw new Error(message)
    console.warn(`Formatting report skipped: ${message}`)
    return null
  }
}

async function formatOptions(prettier, path) {
  const filepath = resolve(root, path)
  const config = await prettier.resolveConfig(filepath, { editorconfig: true })
  const info = await prettier.getFileInfo(filepath, {
    ignorePath: ['.gitignore', '.prettierignore'].map((file) =>
      resolve(root, file)
    ),
    plugins: config?.plugins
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
      hook: { type: 'boolean' }
    }
  })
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
  const prettier = await loadPrettier(selectedMode)
  if (!prettier) return

  const before = base
    ? filesFromGit(git(['ls-tree', '-r', '-z', base]), false)
    : new Map()
  const staged = filesFromGit(git(['ls-files', '--stage', '-z']), true)
  let findings = 0
  let regressions = 0

  for (const [path, objectId] of staged) {
    const oldObjectId = before.get(path)
    if (compare && objectId === oldObjectId) continue
    const options = await formatOptions(prettier, path)
    if (!options || (await isFormatted(prettier, objectId, options))) continue

    const existing =
      selectedMode === 'no-regression' &&
      oldObjectId &&
      !(await isFormatted(prettier, oldObjectId, options))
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
