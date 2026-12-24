import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  chmodSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import test from 'node:test'

const checkScript = resolve('scripts/Test-DotnetSdkAlignment.ps1')
const checkCommand = './scripts/Test-DotnetSdkAlignment.ps1'
const projectPath = 'projects/cli/src/Lunapack.Cli/Lunapack.Cli.csproj'
const lockPath = 'projects/cli/src/Lunapack.Cli/packages.lock.json'
const runtimeIdentifiers = ['linux-arm64', 'linux-x64', 'win-x64']

// Stands in for the dotnet host so each case controls the selected SDK and the
// package versions that SDK implies.
const fakeDotnet = `
$config = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fake-dotnet.json') -Raw | ConvertFrom-Json
Add-Content -LiteralPath (Join-Path $PSScriptRoot 'calls.log') -Value $args[0]
if ($args[0] -eq '--version') {
    Write-Output $config.versionOutput
    exit $config.versionExitCode
}
if ($args[0] -eq 'msbuild') {
    $ErrorActionPreference = 'Continue'
    $config.noiseBefore | Where-Object { $_ } | ForEach-Object { Write-Output $_ }
    $config.errorNoise | Where-Object { $_ } | ForEach-Object { Write-Error $_ }
    Write-Output $config.evaluation
    $config.noiseAfter | Where-Object { $_ } | ForEach-Object { Write-Output $_ }
    exit 0
}
exit 64
`

// A native executable that fails like a dotnet host without a matching SDK.
function writeFailingNativeHost(directory) {
  if (process.platform === 'win32') {
    const path = join(directory, 'dotnet-native.cmd')
    writeFileSync(
      path,
      '@echo A compatible .NET SDK was not found.>&2\r\n@exit /b 145\r\n'
    )
    return path
  }

  const path = join(directory, 'dotnet-native')
  writeFileSync(
    path,
    "#!/bin/sh\necho 'A compatible .NET SDK was not found.' >&2\nexit 145\n"
  )
  chmodSync(path, 0o755)
  return path
}

function createLock(version, overrides = {}) {
  const dependencies = {
    'net11.0': {
      'Microsoft.DotNet.ILCompiler': {
        type: 'Direct',
        requested: `[${version}, )`,
        resolved: version
      },
      'Microsoft.NET.ILLink.Tasks': {
        type: 'Direct',
        requested: `[${version}, )`,
        resolved: version
      },
      YamlDotNet: {
        type: 'Direct',
        requested: '[18.2.0, )',
        resolved: '18.2.0'
      }
    }
  }
  for (const runtimeIdentifier of runtimeIdentifiers) {
    const runtimeVersion = overrides[runtimeIdentifier] ?? version
    dependencies[`net11.0/${runtimeIdentifier}`] = {
      'Microsoft.DotNet.ILCompiler': {
        type: 'Direct',
        requested: `[${version}, )`,
        resolved: version
      },
      [`runtime.${runtimeIdentifier}.Microsoft.DotNet.ILCompiler`]: {
        type: 'Transitive',
        resolved: runtimeVersion
      }
    }
  }
  return { version: 2, dependencies }
}

function runCheck({
  requestedSdk = '11.0.101',
  rollForward = 'disable',
  selectedSdk = '11.0.101',
  versionExitCode = 0,
  versionOutput,
  impliedVersion = '11.0.1',
  lock = createLock('11.0.1'),
  dotnetCommand,
  noiseBefore = [],
  errorNoise = [],
  noiseAfter = [],
  githubActions = 'false',
  failingNativeHost = false,
  inCallerSession = false
} = {}) {
  const root = mkdtempSync(join(tmpdir(), 'luna-sdk-alignment-'))
  try {
    const sdk = { version: requestedSdk }
    if (rollForward) {
      sdk.rollForward = rollForward
    }
    writeFileSync(join(root, 'global.json'), JSON.stringify({ sdk }))
    mkdirSync(join(root, dirname(projectPath)), { recursive: true })
    writeFileSync(join(root, projectPath), '<Project />')
    writeFileSync(join(root, lockPath), JSON.stringify(lock))

    const fakeDirectory = join(root, 'fake')
    mkdirSync(fakeDirectory)
    writeFileSync(join(fakeDirectory, 'dotnet.ps1'), fakeDotnet)
    writeFileSync(
      join(fakeDirectory, 'fake-dotnet.json'),
      JSON.stringify({
        versionExitCode,
        versionOutput: versionOutput ?? selectedSdk,
        noiseBefore,
        errorNoise,
        noiseAfter,
        evaluation: JSON.stringify(
          {
            Properties: { TargetFramework: 'net11.0' },
            Items: {
              KnownILCompilerPack: [
                {
                  TargetFramework: 'net11.0',
                  ILCompilerPackVersion: impliedVersion
                },
                { TargetFramework: 'net10.0', ILCompilerPackVersion: '10.0.16' }
              ],
              KnownILLinkPack: [
                {
                  TargetFramework: 'net11.0',
                  ILLinkPackVersion: impliedVersion
                },
                { TargetFramework: 'net10.0', ILLinkPackVersion: '10.0.16' }
              ]
            }
          },
          null,
          2
        )
      })
    )

    const host = failingNativeHost
      ? writeFailingNativeHost(fakeDirectory)
      : (dotnetCommand ?? join(fakeDirectory, 'dotnet.ps1'))
    // build.ps1 and test.ps1 call the check from their own session, where a
    // caller may turn native exit codes into terminating errors.
    const invocation = inCallerSession
      ? [
          '-Command',
          '$ErrorActionPreference = "Stop"; $PSNativeCommandUseErrorActionPreference = $true; ' +
            '& $env:LUNA_CHECK_SCRIPT -RepositoryRoot $env:LUNA_CHECK_ROOT -DotnetCommand $env:LUNA_CHECK_HOST; ' +
            'exit $LASTEXITCODE'
        ]
      : ['-File', checkScript, '-RepositoryRoot', root, '-DotnetCommand', host]
    const result = spawnSync(
      'pwsh',
      ['-NoLogo', '-NoProfile', '-NonInteractive', ...invocation],
      {
        encoding: 'utf8',
        env: {
          ...process.env,
          GITHUB_ACTIONS: githubActions,
          LUNA_CHECK_SCRIPT: checkScript,
          LUNA_CHECK_ROOT: root,
          LUNA_CHECK_HOST: host
        }
      }
    )
    let calls = []
    try {
      calls = readFileSync(join(fakeDirectory, 'calls.log'), 'utf8')
        .split(/\r?\n/)
        .filter(Boolean)
    } catch {
      // The fake host was never invoked.
    }
    return {
      status: result.status,
      output: `${result.stdout}${result.stderr}`,
      calls
    }
  } finally {
    rmSync(root, { recursive: true, force: true })
  }
}

function assertExplainsRecovery(output) {
  assert.match(
    output,
    /install \.NET SDK 11\.0\.101, the version pinned in global\.json/
  )
  assert.match(
    output,
    /https:\/\/dotnet\.microsoft\.com\/download\/dotnet\/11\.0/
  )
  assert.match(
    output,
    /docs\/internal\/development\/build-lock-files\.md#install-the-pinned-sdk/
  )
  assert.match(output, /dotnet --list-sdks/)
  assert.match(
    output,
    /dotnet restore projects\/cli\/src\/Lunapack\.slnx --force-evaluate/
  )
  assert.match(
    output,
    /dotnet restore projects\/cli\/src\/Lunapack\.slnx --locked-mode/
  )
  assert.match(
    output,
    /Commit global\.json and every changed packages\.lock\.json together/
  )
}

test('Scenario_SdkAlignment_AlignedSdkAndLock_ReportsVersionsAndPasses', () => {
  const result = runCheck()

  assert.equal(result.status, 0, result.output)
  assert.match(
    result.output,
    /global\.json SDK:\s+11\.0\.101 \(rollForward: disable\)/
  )
  assert.match(result.output, /Selected SDK:\s+11\.0\.101/)
  assert.match(
    result.output,
    /SDK implies:\s+Microsoft\.DotNet\.ILCompiler 11\.0\.1/
  )
  for (const runtimeIdentifier of runtimeIdentifiers) {
    assert.match(
      result.output,
      new RegExp(
        `net11\\.0/${runtimeIdentifier}\\s+runtime\\.${runtimeIdentifier}\\.Microsoft\\.DotNet\\.ILCompiler\\s+11\\.0\\.1\\s+ok`
      )
    )
  }
  assert.match(result.output, /are aligned\./)
  assert.doesNotMatch(result.output, /--force-evaluate/)
  assert.deepEqual(result.calls, ['--version', 'msbuild'])
})

test('Scenario_SdkAlignment_OtherSdkPatchSelected_FailsWithRefreshGuidance', () => {
  const result = runCheck({
    rollForward: 'latestPatch',
    selectedSdk: '11.0.102',
    impliedVersion: '11.0.2'
  })

  assert.equal(result.status, 1, result.output)
  assert.match(result.output, /Selected SDK:\s+11\.0\.102/)
  assert.match(
    result.output,
    /selected SDK 11\.0\.102 differs from the SDK 11\.0\.101 pinned in global\.json/
  )
  assert.match(result.output, /sdk\.rollForward to "disable"/)
  assert.match(result.output, /\[11\.0\.1, \) -> 11\.0\.1\s+expected 11\.0\.2/)
  assert.match(result.output, /records 8 Native AOT package entries/)
  assertExplainsRecovery(result.output)
})

test('Scenario_SdkAlignment_StaleRuntimeLockEntry_FailsAndNamesTarget', () => {
  const result = runCheck({
    lock: createLock('11.0.1', { 'linux-arm64': '11.0.0' })
  })

  assert.equal(result.status, 1, result.output)
  assert.match(
    result.output,
    /net11\.0\/linux-arm64\s+runtime\.linux-arm64\.Microsoft\.DotNet\.ILCompiler\s+11\.0\.0\s+expected 11\.0\.1/
  )
  assert.match(
    result.output,
    /records 1 Native AOT package entries .*first: net11\.0\/linux-arm64 runtime\.linux-arm64\.Microsoft\.DotNet\.ILCompiler/
  )
  assert.match(
    result.output,
    /net11\.0\/win-x64\s+runtime\.win-x64\S+\s+11\.0\.1\s+ok/
  )
  assertExplainsRecovery(result.output)
})

test('Scenario_SdkAlignment_LockWithoutAotEntry_Fails', () => {
  const lock = createLock('11.0.1')
  for (const target of Object.values(lock.dependencies)) {
    delete target['Microsoft.NET.ILLink.Tasks']
  }

  const result = runCheck({ lock })

  assert.equal(result.status, 1, result.output)
  assert.match(result.output, /records no Microsoft\.NET\.ILLink\.Tasks entry/)
  assertExplainsRecovery(result.output)
})

test('Scenario_SdkAlignment_PinnedSdkMissing_FailsWithInstallGuidance', () => {
  const result = runCheck({
    versionExitCode: 145,
    versionOutput: 'A compatible .NET SDK was not found.'
  })

  assert.equal(result.status, 1, result.output)
  assert.match(result.output, /Selected SDK:\s+none/)
  assert.match(result.output, /A compatible \.NET SDK was not found\./)
  assert.match(result.output, /global\.json requires exactly 11\.0\.101/)
  assertExplainsRecovery(result.output)
  assert.deepEqual(result.calls, ['--version'])
})

test('Scenario_SdkAlignment_DotnetHostMissing_FailsWithInstallGuidance', () => {
  const result = runCheck({ dotnetCommand: 'luna-missing-dotnet-host' })

  assert.equal(result.status, 1, result.output)
  assert.match(
    result.output,
    /'luna-missing-dotnet-host' command was not found/
  )
  assertExplainsRecovery(result.output)
})

test('Scenario_SdkAlignment_NativeHostFailsInStrictCallerSession_FailsWithInstallGuidance', () => {
  const result = runCheck({ failingNativeHost: true, inCallerSession: true })

  assert.equal(result.status, 1, result.output)
  assert.match(result.output, /Selected SDK:\s+none/)
  assert.match(result.output, /A compatible \.NET SDK was not found\./)
  assert.doesNotMatch(result.output, /NativeCommandExitException/)
  assertExplainsRecovery(result.output)
})

test('Scenario_SdkAlignment_EvaluationOutputHasNoise_ReadsVersionsAndPasses', () => {
  const result = runCheck({
    noiseBefore: [
      'Welcome to .NET 11.0!',
      '{ this banner line is not JSON }',
      ''
    ],
    errorNoise: ['MSBUILD : warning MSB4011: "Sdk.props" cannot be imported.'],
    noiseAfter: ['Build succeeded with 1 warning(s) {details}']
  })

  assert.equal(result.status, 0, result.output)
  assert.match(
    result.output,
    /SDK implies:\s+Microsoft\.DotNet\.ILCompiler 11\.0\.1/
  )
  assert.match(result.output, /are aligned\./)
})

test('Scenario_SdkAlignment_VersionOutputHasNoise_SelectsReportedVersion', () => {
  const result = runCheck({
    versionOutput: ['Welcome to .NET 11.0!', '11.0.101', '']
  })

  assert.equal(result.status, 0, result.output)
  assert.match(result.output, /Selected SDK:\s+11\.0\.101\r?\n/)
})

function assertNoForgedWorkflowCommand(output) {
  const commands = output
    .split(/\r\n|\r|\n/)
    .filter((line) => /^\s*(::|##\[)/.test(line))

  assert.ok(commands.length > 0, output)
  for (const command of commands) {
    assert.match(command, /^::error title=\.NET SDK alignment::/)
  }
}

test('Scenario_SdkAlignment_LockKeysCarryWorkflowCommands_PrintsNoForgedCommand', () => {
  const lock = createLock('11.0.1')
  const stale = {
    'Microsoft.DotNet.ILCompiler': {
      type: 'Direct',
      requested: '[11.0.0, )\n::warning::forged-requested',
      resolved: '11.0.0\r::warning::forged-resolved'
    },
    'runtime.x\n::warning::forged-package\n.Microsoft.DotNet.ILCompiler': {
      type: 'Transitive',
      resolved: '11.0.0'
    }
  }
  lock.dependencies['::warning title=Forged::forged%0Atarget'] = stale
  lock.dependencies['net11.0\n::warning::forged-line'] = stale

  const result = runCheck({ lock, githubActions: 'true' })

  assert.equal(result.status, 1, result.output)
  assert.match(result.output, /records 2 Native AOT package entries/)
  assert.match(
    result.output,
    /^\s+\| ::warning title=Forged::forged%0Atarget /m
  )
  assert.match(
    result.output,
    /^::error title=\.NET SDK alignment::.*first: ::warning title=Forged::forged%250Atarget /m
  )
  assert.match(result.output, /^\s+net11\.0\?::warning::forged-line /m)
  assert.doesNotMatch(result.output, /forged-package/)
  assertNoForgedWorkflowCommand(result.output)
})

test('Scenario_SdkAlignment_HostOutputCarriesWorkflowCommand_PrintsNoForgedCommand', () => {
  const result = runCheck({
    versionExitCode: 145,
    versionOutput: ['::warning::forged-host', '##[error]forged-legacy'],
    rollForward: 'disable\n::warning::forged-roll-forward',
    githubActions: 'true'
  })

  assert.equal(result.status, 1, result.output)
  assert.match(result.output, /\| ::warning::forged-host/)
  assert.match(result.output, /\| ##\[error\]forged-legacy/)
  assertNoForgedWorkflowCommand(result.output)
})

test('Scenario_SdkAlignment_GlobalJsonVersionIsNotAVersion_FailsBeforeCallingHost', () => {
  const result = runCheck({ requestedSdk: '11.0.101\n::warning::forged' })

  assert.notEqual(result.status, 0, result.output)
  assert.match(result.output, /is not an SDK version/)
  assert.doesNotMatch(result.output, /^\s*::/m)
  assert.deepEqual(result.calls, [])
})

test('Scenario_SdkAlignment_RollForwardAllowed_Fails', () => {
  for (const rollForward of ['latestPatch', '']) {
    const result = runCheck({ rollForward })

    assert.equal(result.status, 1, result.output)
    assert.match(result.output, /sdk\.rollForward to "disable"/)
    assertExplainsRecovery(result.output)
  }
})

test('Scenario_GlobalJson_SdkSelection_PinsOneExactVersion', () => {
  const { sdk } = JSON.parse(readFileSync('global.json', 'utf8'))

  assert.match(sdk.version, /^\d+\.\d+\.[1-9]\d{2}(-[0-9A-Za-z.-]+)?$/)
  assert.match(
    '12.0.100-preview.1.25120.13',
    /^\d+\.\d+\.[1-9]\d{2}(-[0-9A-Za-z.-]+)?$/
  )
  assert.equal(sdk.rollForward, 'disable')
})

test('Scenario_CiActions_LockedRestore_FollowsPinnedSdkSetupAndAlignmentCheck', () => {
  const actions = [
    '.github/actions/build-dotnet/action.yml',
    '.github/actions/cli/release/nuget/action.yml',
    '.github/actions/packs/validate/action.yml'
  ]
  for (const path of actions) {
    const action = readFileSync(path, 'utf8')
    const setup = action.indexOf('uses: actions/setup-dotnet@')
    const check = action.indexOf(checkCommand)
    const restore = action.search(/dotnet restore [^\n]*\\?\s*--locked-mode/)

    assert.notEqual(setup, -1, path)
    assert.match(
      action.slice(setup),
      /^[^\n]+\n\s+with:\n\s+global-json-file: global\.json\n/,
      path
    )
    assert.ok(setup < check, `${path} must check alignment after SDK setup`)
    assert.ok(
      check < restore,
      `${path} must check alignment before locked restore`
    )
    assert.doesNotMatch(action, /dotnet-version:/, path)
  }
})

test('Scenario_LocalScripts_LockedRestore_FollowsAlignmentCheck', () => {
  for (const path of ['build.ps1', 'build.sh', 'test.ps1', 'test.sh']) {
    const script = readFileSync(path, 'utf8')
    const check = script.indexOf('scripts/Test-DotnetSdkAlignment.ps1')
    const restore = script.search(/--locked-mode/)

    assert.notEqual(check, -1, path)
    assert.ok(
      check < restore,
      `${path} must check alignment before locked restore`
    )
  }
})

test('Scenario_CliWorkflows_SdkSelection_UsesOnlyRootGlobalJson', () => {
  for (const path of [
    '.github/workflows/cli-verify.yml',
    '.github/actions/cli/build/action.yml'
  ]) {
    const text = readFileSync(path, 'utf8')

    assert.match(text, /global-json-file: global\.json/, path)
    assert.doesNotMatch(text, /dotnet-version:/, path)
  }
})

test('Scenario_PullRequestWorkflows_SdkCheckInputsChange_RunsVerification', () => {
  const expectedPaths = {
    // Runs these tests and the locked restore of the whole solution.
    '.github/workflows/cli-pr.yml': [
      'projects/cli/**',
      'global.json',
      'Directory.*.props',
      'scripts/Test-DotnetSdkAlignment.ps1',
      'build.ps1',
      'build.sh',
      'test.ps1',
      'test.sh',
      '.github/actions/build-dotnet/**',
      '.github/actions/cli/**',
      '.github/actions/packs/validate/**'
    ],
    // Runs the check and the locked restore inside the pack validation action.
    '.github/workflows/packs-pr.yml': [
      'global.json',
      'scripts/Test-DotnetSdkAlignment.ps1',
      '.github/actions/packs/validate/**'
    ]
  }
  for (const [path, expected] of Object.entries(expectedPaths)) {
    const workflow = readFileSync(path, 'utf8')
    const filter = workflow.match(
      /\n {2}pull_request:\n(?: {4}.*\n)*? {4}paths:\n((?: {6}- .*\n)+)/
    )

    assert.ok(filter, `${path} must filter pull requests by path`)
    const paths = [...filter[1].matchAll(/- '([^']+)'/g)].map(
      (match) => match[1]
    )
    for (const expectedPath of expected) {
      assert.ok(
        paths.includes(expectedPath),
        `${path} must run when ${expectedPath} changes`
      )
    }
  }
})
