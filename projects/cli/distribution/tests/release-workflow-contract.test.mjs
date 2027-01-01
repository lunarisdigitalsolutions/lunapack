import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import test from 'node:test'
import { mainRelease } from '../main-release.mjs'
import {
  extractReleaseNotes,
  extractUnreleasedNotes
} from '../extract-release-notes.mjs'

const workflow = readFileSync('.github/workflows/cli.yml', 'utf8')
const toolingWorkflow = readFileSync(
  '.github/workflows/cli-inventory.yml',
  'utf8'
)
const inventoryWorkflow = readFileSync('.github/workflows/sbom.yml', 'utf8')
const verifyWorkflow = readFileSync('.github/workflows/cli-verify.yml', 'utf8')
const prWorkflow = readFileSync('.github/workflows/cli-pr.yml', 'utf8')
const sanityAction = readFileSync(
  '.github/actions/cli/sanity/action.yml',
  'utf8'
)
const websiteWorkflow = readFileSync(
  '.github/workflows/website-pages.yml',
  'utf8'
)
const planJob = verifyWorkflow.slice(
  verifyWorkflow.indexOf('  plan:'),
  verifyWorkflow.indexOf('  build:')
)
const buildJob = verifyWorkflow.slice(verifyWorkflow.indexOf('  build:'))
const imageJob = workflow.slice(
  workflow.indexOf('\n  image:'),
  workflow.indexOf('\n  inventory:')
)
const releaseJob = workflow.slice(workflow.indexOf('\n  release:'))
const sanityScript = readFileSync('scripts/Test-CliSanity.ps1', 'utf8')
const buildAction = readFileSync('.github/actions/cli/build/action.yml', 'utf8')
const dotnetBuildAction = readFileSync(
  '.github/actions/build-dotnet/action.yml',
  'utf8'
)
const releaseSelectorAction = readFileSync(
  '.github/actions/cli/release/action.yml',
  'utf8'
)
const releaseChannelsAction = readFileSync(
  '.github/actions/cli/release/channels/action.yml',
  'utf8'
)
const releasePrepareAction = readFileSync(
  '.github/actions/cli/release/prepare/action.yml',
  'utf8'
)
const releaseGitHubAction = readFileSync(
  '.github/actions/cli/release/github/action.yml',
  'utf8'
)
const releaseContainerAction = readFileSync(
  '.github/actions/cli/release/container/action.yml',
  'utf8'
)
const releaseNpmAction = readFileSync(
  '.github/actions/cli/release/npm/action.yml',
  'utf8'
)
const releaseNuGetAction = readFileSync(
  '.github/actions/cli/release/nuget/action.yml',
  'utf8'
)
const releaseActions = [
  releaseSelectorAction,
  releaseChannelsAction,
  releasePrepareAction,
  releaseGitHubAction,
  releaseContainerAction,
  releaseNpmAction,
  releaseNuGetAction
]
const dockerfile = readFileSync('projects/cli/distribution/Dockerfile', 'utf8')
const pullRequestGateWorkflow = readFileSync(
  '.github/workflows/pull-request-check-gate.yml',
  'utf8'
)
const pullRequestGateScript = readFileSync(
  '.github/scripts/validate-external-checks.js',
  'utf8'
)
const pullRequestGatePackWorkflow = readFileSync(
  'projects/packs/github-pull-request-gate-workflow/1.0.0/targets/.github/workflows/pull-request-check-gate.yml',
  'utf8'
)
const pullRequestGatePackScript = readFileSync(
  'projects/packs/github-pull-request-gate-workflow/1.0.0/targets/.github/scripts/validate-external-checks.js',
  'utf8'
)
const require = createRequire(import.meta.url)
const {
  collectCheckRunProblems
} = require('../../../../.github/scripts/validate-external-checks.js')
const {
  collectCheckRunProblems: collectPackCheckRunProblems
} = require('../../../packs/github-pull-request-gate-workflow/1.0.0/targets/.github/scripts/validate-external-checks.js')

test('Scenario_ReleaseWorkflow_Targets_AllSupportedRidsAreConfigured', () => {
  for (const runtimeIdentifier of [
    'win-x64',
    'linux-x64',
    'linux-arm64',
    'osx-x64',
    'osx-arm64'
  ]) {
    assert.match(
      planJob,
      new RegExp(`'${runtimeIdentifier}' = \\[PSCustomObject\\]@\\{ runner =`)
    )
  }
})

test('Scenario_ReleaseAction_ArchiveSetContainsOnlySupportedTargets', () => {
  for (const archive of [
    'win-x64.zip',
    'linux-x64.tar.gz',
    'linux-arm64.tar.gz',
    'osx-x64.tar.gz',
    'osx-arm64.tar.gz'
  ]) {
    assert.ok(releasePrepareAction.includes(`luna-cli-\${version}-${archive}`))
  }

  assert.match(releasePrepareAction, /Missing CLI archive/)
  assert.match(releasePrepareAction, /Unexpected CLI archive name/)
})

test('Scenario_ReleaseAction_NuGetPublishesRidPackagesBeforePointerPackage', () => {
  assert.match(
    buildAction,
    /dotnet pack projects\/cli\/src\/Lunapack\.Cli\/Lunapack\.Cli\.csproj[\s\S]*--no-build[\s\S]*-p:RuntimeIdentifier="\$RUNTIME_IDENTIFIER"[\s\S]*-p:LunapackPackAsTool=true/
  )
  assert.match(
    buildAction,
    /name: cli-nuget-\$\{\{ inputs\.runtime-identifier \}\}/
  )
  assert.match(releaseNuGetAction, /default: cli-nuget-\*/)
  assert.match(
    releaseNuGetAction,
    /- name: Download RID-specific \.NET tools[\s\S]*path: release-staging\/nuget/
  )
  assert.match(releaseNuGetAction, /Missing RID package/)
  assert.doesNotMatch(
    releasePrepareAction,
    /cli-nuget-|release-staging\/nuget|Missing RID package/
  )
  assert.doesNotMatch(
    releaseGitHubAction,
    /cli-nuget-|release-staging\/nuget|Missing RID package/
  )
  assert.match(
    releaseNuGetAction,
    /pack_arguments=\([\s\S]*-p:MinVerVersionOverride="\$version"[\s\S]*-p:LunapackPackAsTool=true[\s\S]*dotnet pack projects\/cli\/src\/Lunapack\.Cli\/Lunapack\.Cli\.csproj "\$\{pack_arguments\[@\]\}"/
  )

  const ridPackage =
    'Lunaris.Lunapack.Luna.${runtime_identifier}.${VERSION}.nupkg'
  const pointerPackage = 'Lunaris.Lunapack.Luna.${VERSION}.nupkg'
  assert.ok(
    releaseNuGetAction.indexOf(ridPackage) <
      releaseNuGetAction.indexOf(pointerPackage)
  )
})

test('Scenario_ReleaseWorkflow_RegistryPublishingUsesFederatedIdentity', () => {
  assert.doesNotMatch(workflow, /secrets\.(?:NPM_TOKEN|NUGET_API_KEY)/)
  assert.doesNotMatch(workflow, /vars\.NUGET_USER/)
  assert.equal(
    [...workflow.matchAll(/nuget-user: \$\{\{ secrets\.NUGET_USER \}\}/g)]
      .length,
    1
  )
  assert.doesNotMatch(
    releaseNpmAction,
    /npm-token|NPM_CONFIG_USERCONFIG|_authToken/
  )
  assert.equal([...workflow.matchAll(/id-token: write/g)].length, 1)
  assert.match(
    releaseJob,
    /permissions:\s+actions: read\s+contents: write\s+id-token: write/
  )
  assert.doesNotMatch(releaseJob, /packages: write/)
  assert.match(
    imageJob,
    /permissions:\s+actions: read\s+contents: write\s+packages: write/
  )
  assert.doesNotMatch(imageJob, /id-token: write|secrets\.NUGET_USER/)
  assert.match(releaseNpmAction, /npm publish [^\n]+ --provenance /)
  assert.match(
    releaseNpmAction,
    /if \[\[ "\$version" == \*-\* \]\]; then[\s\S]*tag=next/
  )
  assert.match(
    releaseContainerAction,
    /if \[\[ "\$version" == \*-\* \]\]; then[\s\S]*channel=next/
  )
  assert.match(
    releaseNuGetAction,
    /NUGET_API_KEY: \$\{\{ steps\.login\.outputs\.NUGET_API_KEY \}\}/
  )
})

test('Scenario_ReleaseAction_StagesPortableChecksumsAndBoundedNotes', () => {
  assert.match(
    releasePrepareAction,
    /node projects\/cli\/distribution\/extract-release-notes\.mjs/
  )
  assert.match(
    releasePrepareAction,
    /cd release-staging\/distributions[\s\S]*printf '%s\\0' "\$\{expected_archives\[@\]\}" \| xargs -0 sha256sum/
  )
  assert.doesNotMatch(
    releasePrepareAction,
    /printf '%s\\0' "\$\{archives\[@\]\}" \| xargs -0 sha256sum/
  )
})

test('Scenario_StableRelease_ArtifactRunMustMatchReleaseTagCommit', () => {
  assert.match(releasePrepareAction, /git rev-parse "\$TAG\^\{commit\}"/)
  assert.match(releasePrepareAction, /actions\.getWorkflowRun/)
  assert.match(releasePrepareAction, /run\.path/)
  assert.match(releasePrepareAction, /\.github\/workflows\/cli\.yml/)
  assert.match(releasePrepareAction, /run\.head_sha/)
  assert.match(releasePrepareAction, /EXPECTED_SHA/)
  assert.match(releasePrepareAction, /run\.conclusion/)
})

test('Scenario_PullRequestGate_UsesTrustedScriptAndExcludesSkippedChecks', () => {
  assert.match(
    pullRequestGateWorkflow,
    /ref: \$\{\{ github\.event\.pull_request\.base\.sha \|\| github\.event\.repository\.default_branch \}\}/
  )
  assert.match(
    pullRequestGatePackWorkflow,
    /ref: \$\{\{ github\.event\.pull_request\.base\.sha \|\| github\.event\.repository\.default_branch \}\}/
  )
  assert.match(
    pullRequestGateScript,
    /module\.exports = \{ collectCheckRunProblems, validateExternalChecks \}/
  )
  assert.match(
    pullRequestGatePackScript,
    /module\.exports = \{ collectCheckRunProblems, validateExternalChecks \}/
  )

  for (const collectProblems of [
    collectCheckRunProblems,
    collectPackCheckRunProblems
  ]) {
    const summary = collectProblems(
      [
        {
          name: 'Security tests',
          status: 'completed',
          conclusion: 'skipped',
          started_at: '2026-08-31T00:00:00Z'
        },
        {
          name: 'Build',
          status: 'completed',
          conclusion: 'cancelled',
          started_at: '2026-08-31T00:00:00Z'
        }
      ],
      'Validate External Checks',
      []
    )

    assert.deepEqual(summary.failed, [])
    assert.deepEqual(summary.pending, [])
    assert.equal(summary.relevantCount, 0)
    assert.equal(summary.skippedCount, 2)
  }
})

test('Scenario_WebsiteRelease_BuildRunsWithoutDeploymentCredentials', () => {
  const caller = readFileSync('.github/workflows/website.yml', 'utf8')
  assert.doesNotMatch(caller, /^concurrency:|  audit:[\s\S]*concurrency:/m)
  assert.match(
    caller,
    /uses: \.\/\.github\/workflows\/website-pages.yml[\s\S]*audit:\s+needs: pages/
  )
  assert.match(
    caller,
    /  pages:[\s\S]*concurrency:\s+group: github-pages\s+cancel-in-progress: false\s+uses:/
  )
  assert.doesNotMatch(websiteWorkflow, /actions\/sbom\/audit/)
  assert.match(websiteWorkflow, /permissions:\s+contents: read/)
  const buildJob = websiteWorkflow.slice(
    websiteWorkflow.indexOf('  build:'),
    websiteWorkflow.indexOf('  deploy:')
  )
  const deployJob = websiteWorkflow.slice(websiteWorkflow.indexOf('  deploy:'))
  assert.match(buildJob, /permissions:\s+contents: read\s+pages: read/)
  assert.match(buildJob, /uses: \.\/\.github\/actions\/website\/build/)
  assert.doesNotMatch(buildJob, /pages: write|id-token: write|deploy-pages/)
  assert.match(
    deployJob,
    /name: Deploy website[\s\S]*needs: build[\s\S]*permissions:\s+contents: read\s+pages: write\s+id-token: write/
  )
  assert.match(
    deployJob,
    /environment:\s+name: Release\s+url: \$\{\{ steps\.deployment\.outputs\.page_url \}\}/
  )
})

test('Scenario_ReleaseAction_ChangelogContainsOnlyRequestedVersion', () => {
  assert.match(releasePrepareAction, /default: projects\/cli\/CHANGELOG\.md/)

  const changelog = `# Changelog

## Unreleased

Pending.

## Version 1.2.3 - 2026-08-24

Requested notes.

## Version 1.2.2 - 2026-08-23

Older notes.
`

  assert.equal(
    extractReleaseNotes(changelog, '1.2.3'),
    '## Version 1.2.3 - 2026-08-24\n\nRequested notes.\n'
  )
  assert.throws(
    () => extractReleaseNotes(changelog, '9.9.9'),
    /no section for version 9\.9\.9/
  )
})

test('Scenario_PreviewPackage_ChangelogContainsOnlyUnreleasedNotes', () => {
  const changelog = `# Changelog

## Unreleased

Pending preview notes.

## Version 1.2.0 - 2026-08-29

Stable notes.
`

  assert.equal(
    extractUnreleasedNotes(changelog),
    '# Changelog\n\n## Unreleased\n\nPending preview notes.\n'
  )
  assert.throws(
    () => extractUnreleasedNotes('# Changelog\n'),
    /no Unreleased section/
  )
})

test('Scenario_MainPush_OnlyCliChangesPublishPreviews', () => {
  const before = 'a'.repeat(40)
  const after = 'b'.repeat(40)
  for (const [paths, expected] of [
    [['package.json', 'package-lock.json'], 'inventory'],
    [['scripts/Test-DotnetSdkAlignment.ps1'], 'inventory'],
    [['.github/actions/build-dotnet/action.yml'], 'inventory'],
    [
      ['.github/actions/build-dotnet/action.yml', 'projects/cli/src/main.cs'],
      'preview'
    ],
    [
      ['scripts/sbom/bom.py', '.github/actions/sbom/setup/action.yml'],
      'inventory'
    ],
    [['projects/cli/CHANGELOG.md'], 'preview'],
    [['package.json', 'projects/cli/src/main.cs'], 'preview']
  ]) {
    assert.equal(
      mainRelease(before, after, (command, args) => {
        assert.equal(command, 'git')
        assert.deepEqual(args, [
          'diff',
          '--quiet',
          before,
          after,
          '--',
          'projects/cli/'
        ])
        return {
          status: Number(paths.some((path) => path.startsWith(args.at(-1))))
        }
      }),
      expected
    )
  }
  assert.throws(
    () => mainRelease(before, after, () => ({ status: 128 })),
    /Cannot compare/
  )
  assert.match(
    planJob,
    /PUSH_BEFORE: \$\{\{ github.event.before \}\}[\s\S]*main-release\.mjs/
  )
  assert.match(
    releaseJob,
    /release-type == 'preview' && needs.image.result == 'skipped'/
  )
  assert.match(
    toolingWorkflow,
    /needs.verify.outputs.release-type == 'inventory'/
  )
  assert.match(
    inventoryWorkflow,
    /pattern: cli-nuget-\*[\s\S]*packages\.py native/
  )
})

test('Scenario_PendingCliPreview_ToolingPushCannotReplaceIt', () => {
  // Concurrency is applied before a workflow's jobs inspect the push diff.
  // Only CLI changes and tags may enter the serialized publication group.
  assert.match(workflow, /paths:\s+- 'projects\/cli\/\*\*'\s+permissions:/)
  assert.match(
    workflow,
    /group: cli-release-\$\{\{ github.ref \}\}\s+cancel-in-progress: false/
  )
  assert.match(toolingWorkflow, /push:\s+branches:\s+- main\s+paths:/)
  assert.match(toolingWorkflow, /group: cli-inventory-\$\{\{ github.ref \}\}/)
  for (const path of [
    'package*.json',
    'scripts/sbom/**',
    'scripts/Start-LocalOciRegistry.ps1',
    'scripts/Test-DotnetSdkAlignment.ps1',
    '.github/actions/build-dotnet/**',
    '.github/actions/sbom/**',
    '.github/workflows/sbom.yml'
  ]) {
    assert.ok(toolingWorkflow.includes(`- '${path}'`), path)
  }
  assert.doesNotMatch(
    toolingWorkflow,
    /tags:|cli-release-|environment: Release|actions\/cli\/release/
  )
  assert.match(
    toolingWorkflow,
    /cli-verify\.yml\s+with:\s+sbom: true\s+inventory-only: true/
  )
  assert.match(
    toolingWorkflow,
    /workflows\/sbom\.yml[\s\S]*release-type: inventory/
  )
  assert.match(
    verifyWorkflow,
    /inventory-only:\s+type: boolean\s+default: false/
  )
  assert.match(
    planJob,
    /\$selected = \(\$env:INVENTORY_ONLY -eq 'true'\) -eq \(\$mode -eq 'inventory'\)[\s\S]*!\$hasStableTag -and \$selected/
  )
})

test('Scenario_PreviewWorkflow_PublishesOnlyNuGetForCliChangesOnMain', () => {
  assert.match(
    workflow,
    /push:[\s\S]*?tags:\s+- '\*\*'\s+branches:\s+- main\s+paths:\s+- 'projects\/cli\/\*\*'/
  )
  assert.match(workflow, /name: 'CLI: Release'/)
  assert.match(
    planJob,
    /if \(\$env:REF_TYPE -eq 'tag'\)[\s\S]*\$releaseType = 'stable'[\s\S]*\$releaseType = \$env:MAIN_MODE/
  )
  assert.doesNotMatch(workflow, /workflow_dispatch/)
  assert.match(
    planJob,
    /dotnet minver \. --tag-prefix v --default-pre-release-identifiers preview/
  )
  assert.match(
    planJob,
    /release-type: \$\{\{ steps\.targets\.outputs\.release-type \}\}/
  )
  assert.match(planJob, /version: \$\{\{ steps\.targets\.outputs\.version \}\}/)
  assert.match(buildJob, /needs: plan/)
  assert.match(buildJob, /publish-artifacts: 'true'/)
  assert.match(releaseJob, /needs: \[verify, image\]/)
  assert.doesNotMatch(releaseJob, /always\(\)/)
  assert.match(releaseJob, /environment: Release/)
  assert.match(workflow, /cancel-in-progress: false/)
  assert.match(
    planJob,
    /git tag --points-at HEAD \| Where-Object \{ \$_ -cmatch \$stableTagPattern \}/
  )
  assert.match(
    planJob,
    /should-release: \$\{\{ steps\.trigger\.outputs\.should-release \}\}/
  )
  assert.match(
    buildJob,
    /if: \$\{\{ needs\.plan\.outputs\.should-release == 'true' \}\}/
  )
  assert.match(releaseJob, /needs\.verify\.outputs\.should-release == 'true'/)
  assert.match(planJob, /-preview\\\.\(0\|\[1-9\]\[0-9\]\*\)/)
  assert.match(
    releaseNuGetAction,
    /extract-release-notes\.mjs[\s\S]*"\$RUNNER_TEMP\/CHANGELOG\.md" unreleased/
  )
  assert.match(
    releaseNuGetAction,
    /-p:LunapackChangelogPath="\$RUNNER_TEMP\/CHANGELOG\.md"/
  )
  assert.match(
    releaseNuGetAction,
    /- name: Download RID-specific \.NET tools[\s\S]*pattern: \$\{\{ inputs\.artifact-pattern \}\}/
  )
  for (const job of [imageJob, releaseJob]) {
    assert.equal(
      [...job.matchAll(/uses: \.\/\.github\/actions\/cli\/release/g)].length,
      1
    )
  }
  assert.match(
    releaseJob,
    /release-type: \$\{\{ needs\.verify\.outputs\.release-type \}\}/
  )
  assert.match(
    releaseJob,
    /version: \$\{\{ needs\.verify\.outputs\.version \}\}/
  )
  assert.match(releaseJob, /nuget-user: \$\{\{ secrets\.NUGET_USER \}\}/)
  assert.match(releaseNuGetAction, /uses: NuGet\/login@[0-9a-f]{40}/)
  assert.match(releaseNuGetAction, /user: \$\{\{ inputs\.nuget-user \}\}/)
  assert.match(
    releaseSelectorAction,
    /release-type:[\s\S]*?currently publishes NuGet only[\s\S]*?default: stable/
  )
  assert.match(releaseSelectorAction, /image\) channels='github,container'/)
  assert.match(releaseSelectorAction, /packages\) channels='github,npm,nuget'/)
  assert.match(releaseSelectorAction, /channels='nuget'/)
  assert.match(
    releaseSelectorAction,
    /uses: \.\/\.github\/actions\/cli\/release\/channels/
  )
  assert.match(
    releaseSelectorAction,
    /- name: Prepare stable release\r?\n\s+if: \$\{\{ inputs\.release-type == 'stable' \}\}/
  )

  const prepareIndex = releaseSelectorAction.indexOf('Prepare stable release')
  const dispatchIndex = releaseSelectorAction.indexOf(
    'Release selected channels'
  )
  assert.ok(prepareIndex < dispatchIndex)
  assert.doesNotMatch(releaseChannelsAction, /release\/prepare/)

  const githubIndex = releaseChannelsAction.indexOf('Release GitHub channel')
  const containerIndex = releaseChannelsAction.indexOf(
    'Release container channel'
  )
  const npmIndex = releaseChannelsAction.indexOf('Release npm channel')
  const nugetIndex = releaseChannelsAction.indexOf('Release NuGet channel')
  assert.ok(
    githubIndex < containerIndex &&
      containerIndex < npmIndex &&
      npmIndex < nugetIndex
  )
  assert.match(releaseChannelsAction, /Unsupported release channel/)
  assert.match(releaseChannelsAction, /Duplicate release channel/)

  for (const runtimeIdentifier of [
    'win-x64',
    'linux-x64',
    'linux-arm64',
    'osx-x64',
    'osx-arm64'
  ]) {
    assert.match(
      planJob,
      new RegExp(`'${runtimeIdentifier}' = \\[PSCustomObject\\]@\\{ runner =`)
    )
  }

  assert.doesNotMatch(
    releaseNuGetAction,
    /dotnet publish|runtime-identifier|Publish Native AOT preview/
  )
})

test('PR and release exercise the same native lifecycle on every target', () => {
  const buildStepIndex = buildJob.indexOf('- name: Build Luna CLI')
  const sanityStepIndex = buildJob.indexOf('- name: Run CLI sanity check')

  assert.ok(buildStepIndex >= 0)
  assert.ok(sanityStepIndex > buildStepIndex)
  assert.doesNotMatch(workflow, /  sanity-check:/)
  for (const caller of [prWorkflow, workflow]) {
    assert.match(caller, /uses: \.\/\.github\/workflows\/cli-verify\.yml/)
  }
  assert.ok(
    prWorkflow.includes(
      "linux: ${{ github.event.action != 'labeled' || (contains(github.event.pull_request.labels.*.name, 'ci-macos') && contains(github.event.pull_request.labels.*.name, 'ci-windows')) }}"
    )
  )
  for (const [platform, label] of [
    ['macos', 'ci-macos'],
    ['windows', 'ci-windows']
  ]) {
    assert.ok(
      prWorkflow.includes(
        `${platform}: \${{ contains(github.event.pull_request.labels.*.name, '${label}') }}`
      )
    )
  }
  assert.match(prWorkflow, /needs.verify.outputs.full-matrix == 'true'/)
  assert.match(prWorkflow, /dry-run: 'true'/)
  // The report-only benchmark step follows and is conditional; sanity must not be.
  const benchmarkStepIndex = buildJob.indexOf('- name: Run CLI benchmarks')
  assert.ok(benchmarkStepIndex > sanityStepIndex)
  const sanityStep = buildJob.slice(sanityStepIndex, benchmarkStepIndex)
  assert.doesNotMatch(sanityStep, /\bif:/)
  assert.doesNotMatch(sanityStep, /continue-on-error/)
  assert.match(sanityStep, /uses: \.\/\.github\/actions\/cli\/sanity/)
  assert.match(sanityStep, /source-ref: \$\{\{ github\.sha \}\}/)
  assert.match(sanityAction, /HOME: \$\{\{ runner\.temp \}\}\/luna-sanity-home/)
  assert.match(sanityAction, /Join-Path \$env:PUBLISHED_DIRECTORY 'luna\.exe'/)
  assert.match(sanityAction, /Join-Path \$env:PUBLISHED_DIRECTORY 'luna'/)
  assert.doesNotMatch(buildJob, /Download CLI|Check out sanity script/)
  assert.match(sanityAction, /pwsh -NoLogo -NoProfile -NonInteractive/)
  assert.doesNotMatch(buildAction, /Test-CliSanity/)
  assert.match(imageJob, /needs: verify/)
  assert.match(releaseJob, /needs: \[verify, image\]/)
  assert.doesNotMatch(releaseJob, /sanity-check|needs\.sanity-check/)

  for (const command of [
    "@('init')",
    "@('sources', 'list')",
    "@('discover', '--allow-draft', '--versions', '10', '--format', 'json')",
    "@('search', 'luna', '--allow-draft', '--versions', '10', '--format', 'json')",
    "@('validate', 'lunapack-testing@1.0.0')",
    "@('inspect', 'lunapack-testing@1.0.0')",
    "@('outdated')",
    "@('update', 'lunapack-testing', '--scripts', 'skip')",
    "@('uninstall', 'lunapack-testing', '--scripts', 'skip')"
  ]) {
    assert.ok(sanityScript.includes(command))
  }

  assert.match(sanityScript, /RedirectStandardInput = \$true/)
  assert.match(sanityScript, /StandardInput\.Close\(\)/)
  assert.match(sanityScript, /Get-Command .* \|\s+Select-Object -First 1/)
  for (const parameter of [
    'projectName=Sanity Check',
    'includeOptional=true',
    'profile=full',
    'features=docs',
    'features=ci',
    'features=scripts'
  ]) {
    assert.ok(sanityScript.includes(`'${parameter}'`))
  }

  assert.equal([...sanityScript.matchAll(/@\('audit'\)/g)].length, 3)
  assert.doesNotMatch(sanityScript, /'--scripts', '(?:prompt|run)'/)
})

test('Scenario_ReleaseWorkflow_AcceptsOnlyOciSafeSemanticVersions', () => {
  assert.match(planJob, /-cnotmatch/)
  const workflowPattern = planJob.match(/-cnotmatch '([^']+)'/)[1]
  const releasePattern = releasePrepareAction.match(
    /\[\[ ! "\$TAG" =~ (\^v[^\n]+) \]\]/
  )[1]
  const patterns = [new RegExp(workflowPattern), new RegExp(releasePattern)]

  for (const version of [
    'v0.0.0',
    'v1.2.3',
    'v1.2.3-alpha',
    'v1.2.3-alpha.1',
    'v1.2.3-0.3.7',
    'v1.2.3-x.7.z.92'
  ]) {
    for (const pattern of patterns) {
      assert.match(version, pattern)
    }
  }

  for (const version of [
    '1.2.3',
    'V1.2.3',
    'v01.2.3',
    'v1.02.3',
    'v1.2.03',
    'v1.2.3-01',
    'v1.2.3-alpha.01',
    'v1.2.3-',
    'v1.2.3+build.1',
    'v١.2.3'
  ]) {
    for (const pattern of patterns) {
      assert.doesNotMatch(version, pattern)
    }
  }

  assert.match(planJob, /without build metadata/)
  assert.match(releasePrepareAction, /without build metadata/)
})

test('Scenario_ReleaseWorkflow_RunsAreBoundedAndSerialized', () => {
  assert.match(
    workflow,
    /concurrency:\s+group: cli-release-\$\{\{ github\.ref \}\}/
  )
  assert.match(workflow, /cancel-in-progress: false/)
  for (const job of [planJob, buildJob, imageJob, releaseJob]) {
    assert.match(job, /timeout-minutes: \d+/)
  }
  assert.match(buildAction, /default: '3'/)
  assert.match(
    buildAction,
    /retention-days: \$\{\{ inputs\.artifact-retention-days \}\}/
  )
})

test('Scenario_CliBuild_CoverageIsInstrumentedAndPublishedToSummary', () => {
  const solution = readFileSync('projects/cli/src/Lunapack.slnx', 'utf8')
  for (const project of [
    'Lunapack.Cli.UnitTests',
    'Lunapack.Cli.IntegrationTests',
    'Lunapack.Cli.SecurityTests'
  ]) {
    assert.ok(solution.includes(`${project}/${project}.csproj`))
  }

  assert.match(
    buildAction,
    /test-project-paths:\r?\n.*\r?\n.*\r?\n\s+default: ''/
  )
  assert.match(
    buildAction,
    /isolated-test-project-paths: \|\r?\n\s+projects\/cli\/src\/Lunapack\.Cli\.UnitTests\/Lunapack\.Cli\.UnitTests\.csproj\r?\n\s+projects\/cli\/src\/Lunapack\.Cli\.SecurityTests\/Lunapack\.Cli\.SecurityTests\.csproj/
  )
  assert.doesNotMatch(buildAction, /coverage-settings-path/)
  assert.match(
    dotnetBuildAction,
    /test-build-configuration:[\s\S]*default: Debug/
  )
  assert.doesNotMatch(dotnetBuildAction, /coverage-settings-path/)
  assert.match(dotnetBuildAction, /'--max-parallel-test-modules'\s+'3'/)
  assert.match(dotnetBuildAction, /'--results-directory-layout'\s+'per-module'/)
  assert.match(dotnetBuildAction, /'--no-artifact-post-processing'/)
  assert.match(dotnetBuildAction, /'--coverage'/)
  assert.match(
    dotnetBuildAction,
    /'--coverage-output-format'[\s\S]*'cobertura'/
  )
  assert.match(
    dotnetBuildAction,
    /dorny\/test-reporter@[0-9a-f]{40} # v3\.3\.1/
  )
  assert.match(dotnetBuildAction, /reporter: dotnet-trx/)
  assert.match(
    dotnetBuildAction,
    /danielpalme\/ReportGenerator-GitHub-Action@[0-9a-f]{40}\s/
  )
  assert.match(
    dotnetBuildAction,
    /dotnet-test-results\/\*\/\*\/\*\/coverage\.cobertura\.xml/
  )
  assert.match(dotnetBuildAction, /reporttypes: MarkdownSummaryGithub/)
  assert.match(dotnetBuildAction, /GITHUB_STEP_SUMMARY/)
})

test('Scenario_CliBuild_TestFailuresAreSummarizedWithoutBlockingOtherSuites', () => {
  const testStep = dotnetBuildAction.slice(
    dotnetBuildAction.indexOf('- name: Run tests'),
    dotnetBuildAction.indexOf('- name: Upload test report')
  )
  assert.match(
    testStep,
    /foreach \(\$target in \$targets\) \{[\s\S]*\$failures\.Add/
  )
  assert.match(
    testStep,
    /'--'\s+'--minimum-expected-tests'\s+'1'\s+'--timeout'\s+'15m'/
  )
  assert.match(testStep, /'\/\*\/\*\/\*\/\*\[Category!=IsolatedProcess\]'/)
  assert.match(testStep, /'\/\*\/\*\/\*\/\*\[Category=IsolatedProcess\]'/)
  assert.match(testStep, /\$projectArguments = @\('--no-build'\)/)
  assert.match(
    testStep,
    /dotnet @testArguments --treenode-filter "\$\(\$target\.TreeNodeFilter\)"/
  )
  assert.match(
    testStep,
    /if \(\$target\.Phase -eq 'isolated'\) \{[^}]*\$testArguments \+= @\('--ignore-exit-code', '9'\)/
  )
  assert.match(testStep, /RunInfo\[@outcome="Error"\]/)
  assert.match(testStep, /No TRX report\./)
  assert.match(testStep, /<details>[\s\S]*GITHUB_STEP_SUMMARY[\s\S]*exit 1/)

  const reportStep = dotnetBuildAction.slice(
    dotnetBuildAction.indexOf('- name: Upload test report'),
    dotnetBuildAction.indexOf('- name: Generate test coverage report')
  )
  assert.match(
    reportStep,
    /if:.*!cancelled\(\).*steps\.tests\.outcome == 'failure'/
  )
  assert.match(reportStep, /use-actions-summary: true/)
  assert.match(reportStep, /list-tests: failed/)
  assert.match(reportStep, /collapsed: always/)
  assert.match(
    reportStep,
    /fail-on-empty: \$\{\{ steps\.tests\.outcome == 'success' \}\}/
  )
})

test('Scenario_CliVerify_KeepsTestHostDiagnosticsAfterTimeout', () => {
  const buildJob = verifyWorkflow.slice(verifyWorkflow.indexOf('\n  build:'))
  const buildStep = buildJob.slice(
    buildJob.indexOf('- name: Build Luna CLI'),
    buildJob.indexOf('- name: Retain test host diagnostics')
  )
  const diagnosticsStep = buildJob.slice(
    buildJob.indexOf('- name: Retain test host diagnostics'),
    buildJob.indexOf('- name: Run CLI sanity check')
  )
  const minutes = (text, indent) =>
    Number(
      new RegExp(`\\n {${indent}}timeout-minutes: ([0-9]+)\\r?\\n`).exec(
        text
      )[1]
    )

  // The step must end first. After the job limit, GitHub allows only a short cleanup.
  assert.ok(
    minutes(buildJob, 4) - minutes(buildStep, 8) >= minutes(diagnosticsStep, 8)
  )
  assert.match(buildStep, /\n {8}id: build\r?\n/)
  assert.match(
    diagnosticsStep,
    /if: \$\{\{ \(failure\(\) \|\| cancelled\(\)\) && steps\.build\.outcome != 'success' \}\}/
  )
  assert.match(diagnosticsStep, /dotnet-test-results\/\*\*\/\*\.diag/)
  assert.match(diagnosticsStep, /dotnet-test-results\/\*\*\/\*\.trx/)

  // A timeout of the action skips its remaining steps, so it must not own the upload.
  assert.doesNotMatch(dotnetBuildAction, /name: test-host-/)
})

test('Scenario_CliBuild_OnlyLinuxX64CollectsCoverage', () => {
  assert.match(
    verifyWorkflow,
    /should-collect-coverage: \$\{\{ matrix\.runtimeIdentifier == 'linux-x64' \}\}/
  )
  for (const action of [buildAction, dotnetBuildAction]) {
    assert.match(
      action,
      /should-collect-coverage:\r?\n.*\r?\n.*\r?\n\s+default: 'true'/
    )
  }
  assert.match(
    buildAction,
    /should-collect-coverage: \$\{\{ inputs\.should-collect-coverage \}\}/
  )
  assert.match(
    dotnetBuildAction,
    /if \(\$collectCoverage -and \$target\.Phase -ne 'native'\) \{\s+'--coverage'/
  )
  // Without coverage, no report exists for these steps.
  for (const step of [
    'Generate test coverage report',
    'Publish test coverage report'
  ]) {
    assert.match(
      dotnetBuildAction,
      new RegExp(
        `- name: ${step}\\r?\\n\\s+if: \\$\\{\\{ inputs\\.should-collect-coverage == 'true' && steps\\.tests\\.outcome == 'success' \\}\\}`
      )
    )
  }
})

test('Scenario_CliBuild_ProcessTestsRunAgainstPublishedBinary', () => {
  assert.match(
    buildAction,
    /native-test-project-paths: projects\/cli\/src\/Lunapack\.Cli\.IntegrationTests\/Lunapack\.Cli\.IntegrationTests\.csproj\r?\n/
  )
  assert.match(
    buildAction,
    /published-cli-path: projects\/cli\/src\/Lunapack\.Cli\/bin\/Release\/net11\.0\/\$\{\{ inputs\.runtime-identifier \}\}\/publish\/luna\$\{\{ startsWith\(inputs\.runtime-identifier, 'win-'\) && '\.exe' \|\| '' \}\}/
  )
  assert.ok(
    dotnetBuildAction.indexOf('- name: Publish runtime-specific project') <
      dotnetBuildAction.indexOf('- name: Run tests')
  )
  assert.match(
    dotnetBuildAction,
    /Resolve-Path -LiteralPath \$env:PUBLISHED_CLI_PATH/
  )
  assert.match(
    dotnetBuildAction,
    /\$runsPublishedCli = -not \$collectCoverage -or \$target\.Phase -eq 'native'\s+\$env:LUNAPACK_TEST_CLI_PATH = \$runsPublishedCli \? \$publishedCliPath : \$null/
  )
  assert.match(dotnetBuildAction, /'\/\*\/\*\/\*\/\*\[Category=NativeBuild\]'/)

  // The filter must select at least the template tests, or the phase proves nothing.
  const templateTests = readFileSync(
    'projects/cli/src/Lunapack.Cli.IntegrationTests/Scenarios/Packs/TemplateSurfaceProcessTests.cs',
    'utf8'
  )
  assert.match(templateTests, /\[Category\("NativeBuild"\)\]/)
})

test('Scenario_ReleaseAction_ThirdPartyActionsUseCommitPins', () => {
  const externalActions = releaseActions.flatMap((action) => [
    ...action.matchAll(
      /^[ \t]*uses: ([^./\s][^\s@]+)@(\S+)(?:[ \t]+#.*)?\r?$/gm
    )
  ])
  assert.ok(externalActions.length > 0)
  for (const [, action, reference] of externalActions) {
    assert.match(reference, /^[0-9a-f]{40}$/, `${action} must use a commit SHA`)
  }
})

test('Scenario_ReleaseAction_DryRunSkipsEveryPublishingStep', () => {
  for (const action of [
    releaseGitHubAction,
    releaseContainerAction,
    releaseNpmAction,
    releaseNuGetAction
  ]) {
    assert.match(action, /dry-run:[\s\S]*default: 'false'/)
  }

  assert.match(
    releaseGitHubAction,
    /- name: Check for a previously published release\r?\n\s+if: \$\{\{ inputs\.dry-run != 'true' \}\}/
  )
  assert.match(
    releaseContainerAction,
    /- name: Authenticate to GitHub Container Registry\r?\n\s+if: \$\{\{ inputs\.dry-run != 'true' \}\}/
  )
  for (const step of [
    'Publish npm platform packages',
    'Publish npm entry package'
  ]) {
    assert.match(
      releaseNpmAction,
      new RegExp(
        `- name: ${step}\\r?\\n\\s+if: \\$\\{\\{ inputs\\.dry-run != 'true' \\}\\}`
      )
    )
  }
  assert.match(
    releaseNuGetAction,
    /- name: NuGet login\r?\n\s+id: login\r?\n\s+if: \$\{\{ inputs\.dry-run != 'true' \}\}/
  )
  assert.match(
    releaseNuGetAction,
    /- name: Publish \.NET tools\r?\n\s+if: \$\{\{ inputs\.dry-run != 'true' \}\}/
  )
})

test('Scenario_ReleaseAction_OnlyFinalizeAfterImageAndProductionInventories', () => {
  assert.match(releaseGitHubAction, /github-release\.mjs preflight/)
  assert.doesNotMatch(releaseGitHubAction, /gh release (create|upload|edit)/)
  assert.equal(
    [...releaseChannelsAction.matchAll(/env.LUNA_ALREADY_PUBLISHED != 'true'/g)]
      .length,
    3
  )
  assert.match(workflow, /needs.release.outputs.published != 'true'/)
  assert.match(
    inventoryWorkflow,
    /assemble:\s+needs: image[\s\S]*needs.image.result == 'success'[\s\S]*rollup\.py[\s\S]*publish:\s+needs: assemble[\s\S]*name: github-assets[\s\S]*name: distribution-inventories[\s\S]*github-release\.mjs publish/
  )
  const rescan = readFileSync('.github/workflows/sbom-rescan.yml', 'utf8')
  assert.match(
    rescan,
    /git ls-tree[\s\S]*Skipping legacy stable release[\s\S]*gh release download[\s\S]*test -s sbom\/production.cdx.json[\s\S]*steps.download.outputs.available/
  )
})

test('Scenario_ContainerImage_UsesPublishedBinaryAndNonRootRuntime', () => {
  assert.equal((dockerfile.match(/^FROM /gm) ?? []).length, 1)
  assert.match(
    dockerfile,
    /^FROM mcr\.microsoft\.com\/dotnet\/runtime-deps:11\.0-resolute-chiseled-extra@sha256:[0-9a-f]{64}$/m
  )
  assert.match(dockerfile, /^COPY --chmod=0555 luna \/usr\/local\/bin\/luna$/m)
  assert.match(dockerfile, /^USER app$/m)
  assert.match(dockerfile, /^ENTRYPOINT \["\/usr\/local\/bin\/luna"\]$/m)
  assert.doesNotMatch(dockerfile, /^RUN /m)
})

test('Scenario_SbomGeneration_OnlyTrustedReleaseCallsOptIn', () => {
  assert.match(verifyWorkflow, /sbom:\s+type: boolean\s+default: false/)
  assert.match(workflow, /cli-verify\.yml\s+with:\s+sbom: true/)
  assert.match(
    buildJob,
    /sbom: \$\{\{ inputs.sbom && github.event_name == 'push' && \(github.ref == 'refs\/heads\/main' \|\| startsWith\(github.ref, 'refs\/tags\/v'\)\)/
  )
  for (const file of ['cli-pr', 'packs-pr', 'website-pr']) {
    assert.doesNotMatch(
      readFileSync(`.github/workflows/${file}.yml`, 'utf8'),
      /sbom|LUNA_WEBPACK_EVIDENCE/i
    )
  }
  for (const action of [releaseNuGetAction, releaseSelectorAction]) {
    assert.match(
      action,
      /inputs.dry-run != 'true' && github.event_name == 'push'/
    )
  }
  assert.match(
    buildAction,
    /if: \$\{\{ inputs.sbom == 'true' \}\}[\s\S]*native\.py[\s\S]*Compress-Archive[\s\S]*tar -C/
  )
  assert.match(
    websiteWorkflow,
    /LUNA_WEBPACK_EVIDENCE[\s\S]*actions\/sbom\/website[\s\S]*upload-pages-artifact/
  )
  assert.match(
    releaseNuGetAction,
    /packages\.py nuget[\s\S]*dotnet pack[\s\S]*packages\.py verify[\s\S]*dotnet nuget push/
  )
})

test('Scenario_PackageRetry_ReusesSuccessfulImageJobAndChecksPayload', () => {
  assert.match(
    imageJob,
    /release-type == 'stable' && startsWith\(github.ref, 'refs\/tags\/v'\)/
  )
  assert.match(
    imageJob,
    /environment: Release[\s\S]*phase: image[\s\S]*name: image-inputs[\s\S]*release-staging\/image.json[\s\S]*native\/linux-x64\/luna[\s\S]*native\/linux-x64\/bom.cdx.json/
  )
  assert.match(
    releaseJob,
    /needs: \[verify, image\][\s\S]*release-type == 'stable' && needs.image.result == 'success' && needs.image.outputs.published != 'true'[\s\S]*environment: Release[\s\S]*phase: packages/
  )
  assert.doesNotMatch(
    releaseJob,
    /phase: image|name: image-inputs|release\/container/
  )
  assert.match(
    releaseSelectorAction,
    /inputs.phase == 'packages' && inputs.release-type == 'stable' && inputs.dry-run != 'true'[\s\S]*name: image-inputs[\s\S]*containerimage.digest[\s\S]*for file in luna bom.cdx.json[\s\S]*cmp .*image-inputs.*release-staging[\s\S]*Release selected channels/
  )
  assert.match(
    workflow,
    /inventory:\s+needs: \[verify, release\][\s\S]*needs.release.result == 'success'/
  )
})

test('Scenario_ReleaseAction_ContainerUsesExistingLinuxArtifact', () => {
  assert.match(
    releaseContainerAction,
    /uses: docker\/setup-buildx-action@[0-9a-f]{40}/
  )
  assert.match(
    releaseContainerAction,
    /packages\/native\/linux-x64\/luna[\s\S]*docker buildx build/
  )
  assert.doesNotMatch(releaseContainerAction, /tar -xzf|trivy|oras attach/)
  assert.match(
    releaseContainerAction,
    /--metadata-file release-staging\/image.json/
  )
  assert.match(
    inventoryWorkflow,
    /name: image-inputs[\s\S]*containerimage.digest[\s\S]*trivy image.*"\$image"[\s\S]*oras attach.*"\$image"[\s\S]*needs: image/
  )
  assert.match(
    releaseContainerAction,
    /image="ghcr\.io\/\$\{GITHUB_REPOSITORY_OWNER,,\}\/lunapack"/
  )
  assert.match(releaseContainerAction, /output=\(--load\)/)
  assert.match(
    releaseContainerAction,
    /output=\(--push --provenance=mode=max --sbom=true\)/
  )
})
