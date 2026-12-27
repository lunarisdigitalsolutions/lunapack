// A stand-in for the GitHub CLI, for the tests of the scripts that read or
// change settings on GitHub. It keeps rulesets and labels in a file and
// writes down every call, so a test never reaches GitHub.

import { chmodSync, copyFileSync, readFileSync, writeFileSync } from 'node:fs'
import { delimiter, dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const stubSource = join(
  dirname(fileURLToPath(import.meta.url)),
  '..',
  'fixtures',
  'github',
  'gh'
)

export const stubRepositoryName = 'example-org/example'

// Puts the stand-in for gh into the folder and returns an environment that
// has the folder first on the PATH.
export function createGhStub(folder, state = {}) {
  copyFileSync(stubSource, join(folder, 'gh'))
  chmodSync(join(folder, 'gh'), 0o755)
  // On Windows, PowerShell starts this script for the command "gh".
  writeFileSync(
    join(folder, 'gh.ps1'),
    "& node (Join-Path $PSScriptRoot 'gh') @args\nexit $LASTEXITCODE\n"
  )
  writeFileSync(
    join(folder, 'state.json'),
    JSON.stringify({
      signedIn: true,
      admin: true,
      canWriteLabels: true,
      repository: stubRepositoryName,
      rulesets: [],
      labels: [],
      ...state
    })
  )
  writeFileSync(join(folder, 'calls.jsonl'), '')
  return {
    env: { PATH: `${folder}${delimiter}${process.env.PATH}` },
    state: () => JSON.parse(readFileSync(join(folder, 'state.json'), 'utf8')),
    calls: () =>
      readFileSync(join(folder, 'calls.jsonl'), 'utf8')
        .split('\n')
        .filter(Boolean)
        .map((line) => JSON.parse(line)),
    reset: () => writeFileSync(join(folder, 'calls.jsonl'), '')
  }
}

// The calls that would change something on GitHub.
export const changingCalls = (calls) =>
  calls.filter(
    (args) =>
      (args[0] === 'api' && args[args.indexOf('--method') + 1] !== 'GET') ||
      (args[0] === 'label' && args[1] !== 'list') ||
      !['api', 'label', 'auth', 'repo'].includes(args[0])
  )
