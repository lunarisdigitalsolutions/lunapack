#Requires -PSEdition Core

<#
.SYNOPSIS
Runs isolated Git and OCI Luna CLI pack lifecycles and reports raw timings.

.DESCRIPTION
Git and OCI use separate workspaces and source lists. The local OCI fixture is
served over HTTPS with a generated CA exposed only through
LUNAPACK_OCI_TEST_CA_CERTIFICATE for this process and its child processes. Cache
hit and network/miss budgets are independent per provider. A zero budget
disables only that gate. Timing assertions run after the complete provider
reports have been written.
#>
[CmdletBinding()]
param(
    [string]$LunaPath = 'luna',
    [string]$SourceRef = 'main',
    [string]$Workspace = (Join-Path ([System.IO.Path]::GetTempPath()) "luna-sanity-$([guid]::NewGuid().ToString('N'))"),
    [ValidateRange(0, 3600)]
    [double]$GitCachedOperationBudgetSeconds = 15,
    [ValidateRange(0, 3600)]
    [double]$GitNetworkOperationBudgetSeconds = 90,
    [ValidateRange(0, 3600)]
    [double]$OciCachedOperationBudgetSeconds = 30,
    [ValidateRange(0, 3600)]
    [double]$OciNetworkOperationBudgetSeconds = 120,
    [ValidateRange(0, 3600)]
    [Nullable[double]]$CachedOperationBudgetSeconds,
    [ValidateRange(0, 3600)]
    [Nullable[double]]$NetworkOperationBudgetSeconds,
    [string]$OciRegistryUrl,
    [string]$OciTestCaCertificate,
    [string]$OciRegistryStateDirectory,
    [string]$TimingReportPath,
    [string]$RawTimingReportPath,
    [switch]$TimingBudgetSelfTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (
    $PSBoundParameters.ContainsKey('CachedOperationBudgetSeconds') -and
    $null -ne $CachedOperationBudgetSeconds
) {
    if (-not $PSBoundParameters.ContainsKey('GitCachedOperationBudgetSeconds')) {
        $GitCachedOperationBudgetSeconds = $CachedOperationBudgetSeconds.Value
    }
    if (-not $PSBoundParameters.ContainsKey('OciCachedOperationBudgetSeconds')) {
        $OciCachedOperationBudgetSeconds = $CachedOperationBudgetSeconds.Value
    }
}
if (
    $PSBoundParameters.ContainsKey('NetworkOperationBudgetSeconds') -and
    $null -ne $NetworkOperationBudgetSeconds
) {
    if (-not $PSBoundParameters.ContainsKey('GitNetworkOperationBudgetSeconds')) {
        $GitNetworkOperationBudgetSeconds = $NetworkOperationBudgetSeconds.Value
    }
    if (-not $PSBoundParameters.ContainsKey('OciNetworkOperationBudgetSeconds')) {
        $OciNetworkOperationBudgetSeconds = $NetworkOperationBudgetSeconds.Value
    }
}

$lunaExecutable = if ($TimingBudgetSelfTest) {
    $LunaPath
}
else {
    $lunaCommand = Get-Command $LunaPath -CommandType Application -ErrorAction Stop |
        Select-Object -First 1
    $lunaCommand.Source
}
$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$workspacePath = [System.IO.Path]::GetFullPath($Workspace)
$gitWorkspacePath = Join-Path $workspacePath 'git'
$ociWorkspacePath = Join-Path $workspacePath 'oci'
$removeWorkspace = -not $PSBoundParameters.ContainsKey('Workspace')
$startRegistryScript = Join-Path $PSScriptRoot 'Start-LocalOciRegistry.ps1'
$stopRegistryScript = Join-Path $PSScriptRoot 'Stop-LocalOciRegistry.ps1'
$testCaEnvironmentVariable = 'LUNAPACK_OCI_TEST_CA_CERTIFICATE'
$userProfileEnvironmentVariable = 'LUNAPACK_USER_PROFILE'
$previousTestCa = [System.Environment]::GetEnvironmentVariable(
    $testCaEnvironmentVariable,
    [System.EnvironmentVariableTarget]::Process
)
$previousUserProfile = [System.Environment]::GetEnvironmentVariable(
    $userProfileEnvironmentVariable,
    [System.EnvironmentVariableTarget]::Process
)
$registryState = $null
$timings = [System.Collections.Generic.List[pscustomobject]]::new()
$budgets = @{
    Git = @{
        Cached  = $GitCachedOperationBudgetSeconds
        Network = $GitNetworkOperationBudgetSeconds
    }
    OCI = @{
        Cached  = $OciCachedOperationBudgetSeconds
        Network = $OciNetworkOperationBudgetSeconds
    }
}
$providerSourceNames = @{
    Git = 'sanity-git'
    OCI = 'sanity-oci'
}

function Get-Budget {
    param(
        [Parameter(Mandatory)]
        [string]$Provider,
        [Parameter(Mandatory)]
        [string]$CacheState
    )

    if ($CacheState -eq 'not-applicable') {
        return 0.0
    }
    $tier = if ($CacheState -eq 'hit') { 'Cached' } else { 'Network' }
    return [double]$budgets[$Provider][$tier]
}

function Get-TimingStatus {
    param(
        [Parameter(Mandatory)]
        [int]$ExitCode,
        [Parameter(Mandatory)]
        [double]$ElapsedSeconds,
        [Parameter(Mandatory)]
        [double]$Budget
    )

    if ($ExitCode -ne 0) {
        return 'command-failed'
    }
    if ($Budget -eq 0) {
        return 'disabled'
    }
    if ($ElapsedSeconds -gt $Budget) {
        return 'failed'
    }
    return 'passed'
}

function Invoke-Luna {
    param(
        [Parameter(Mandatory)]
        [string]$Provider,
        [Parameter(Mandatory)]
        [string]$WorkingDirectory,
        [Parameter(Mandatory)]
        [string[]]$Arguments,
        [Parameter(Mandatory)]
        [string]$Phase,
        [ValidateSet('miss', 'hit', 'network', 'not-applicable')]
        [string]$CacheState = 'not-applicable',
        [switch]$Quiet,
        [switch]$Untimed
    )

    Write-Information "[$Provider] luna $($Arguments -join ' ')" -InformationAction Continue
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $lunaExecutable
    $startInfo.WorkingDirectory = $WorkingDirectory
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        if (-not $process.Start()) {
            throw "Unable to start Luna CLI for the $Provider phase."
        }
        $standardOutput = $process.StandardOutput.ReadToEndAsync()
        $standardError = $process.StandardError.ReadToEndAsync()
        $process.StandardInput.Close()
        $process.WaitForExit()
        $stopwatch.Stop()
        $output = $standardOutput.GetAwaiter().GetResult()
        $errorOutput = $standardError.GetAwaiter().GetResult()
        $exitCode = $process.ExitCode
    }
    finally {
        if (-not $process.HasExited) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $process.Dispose()
    }

    if (-not $Quiet) {
        if (-not [string]::IsNullOrWhiteSpace($output)) {
            Write-Information $output.TrimEnd() -InformationAction Continue
        }
        if (-not [string]::IsNullOrWhiteSpace($errorOutput)) {
            Write-Information $errorOutput.TrimEnd() -InformationAction Continue
        }
    }

    $elapsedSeconds = $stopwatch.Elapsed.TotalSeconds
    if (-not $Untimed) {
        $budget = Get-Budget -Provider $Provider -CacheState $CacheState
        $status = Get-TimingStatus `
            -ExitCode $exitCode `
            -ElapsedSeconds $elapsedSeconds `
            -Budget $budget
        $tier = if ($CacheState -eq 'hit') { 'Cached' } else { 'Network' }
        if ($CacheState -eq 'not-applicable') {
            $tier = 'Not applicable'
        }
        $timings.Add([pscustomobject]@{
                Provider    = $Provider
                Command     = $Arguments[0]
                Phase       = $Phase
                CacheState  = $CacheState
                Tier        = $tier
                RawSeconds  = $elapsedSeconds
                Budget      = $budget
                Status      = $status
                ExitCode    = $exitCode
            })
        Write-Information (
            "  completed in {0:N3}s ({1}, {2}, {3})" -f
                $elapsedSeconds,
                $CacheState,
                $Phase,
                $status
        ) -InformationAction Continue
    }

    if ($exitCode -ne 0) {
        throw "[$Provider] luna $($Arguments -join ' ') failed with exit code $exitCode.$([Environment]::NewLine)$errorOutput$output"
    }

    return [pscustomobject]@{
        Output  = $output
        Error   = $errorOutput
        Seconds = $elapsedSeconds
    }
}

function Format-ElapsedSecond([double]$Value) {
    return $Value.ToString('0.000000', [System.Globalization.CultureInfo]::InvariantCulture)
}

function ConvertTo-PlainText([string]$Value) {
    return [regex]::Replace($Value, '\x1B\[[0-?]*[ -/]*[@-~]', '')
}

function Write-TimingReport {
    if ($timings.Count -eq 0) {
        return
    }

    $lines = [System.Collections.Generic.List[string]]::new()
    $runtimeIdentifier = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
    foreach ($provider in @('Git', 'OCI')) {
        $providerTimings = @($timings | Where-Object Provider -EQ $provider)
        if ($providerTimings.Count -eq 0) {
            continue
        }
        $providerTotal = ($providerTimings | Measure-Object -Property RawSeconds -Sum).Sum
        $lines.Add("### Luna CLI $provider timings ($runtimeIdentifier)")
        $lines.Add('')
        $lines.Add('| Command | Phase | Cache state | Tier | Raw seconds | Budget | Status |')
        $lines.Add('| --- | --- | --- | --- | ---: | ---: | --- |')
        foreach ($timing in $providerTimings) {
            $budgetText = if ($timing.Budget -gt 0) {
                Format-ElapsedSecond $timing.Budget
            }
            else {
                'disabled'
            }
            $statusText = switch ($timing.Status) {
                'passed' { 'PASS' }
                'failed' { 'FAIL' }
                'command-failed' { 'COMMAND FAILED' }
                default { 'NOT GATED' }
            }
            $lines.Add(
                "| ``$($timing.Command)`` | $($timing.Phase) | $($timing.CacheState) | $($timing.Tier) | $(Format-ElapsedSecond $timing.RawSeconds) | $budgetText | $statusText |"
            )
        }
        $lines.Add("| **Total** | | | | **$(Format-ElapsedSecond $providerTotal)** | | |")
        $lines.Add('')
    }

    $lines | ForEach-Object { Write-Information $_ -InformationAction Continue }
    if ($TimingReportPath) {
        $reportDirectory = Split-Path -Parent $TimingReportPath
        if ($reportDirectory -and -not (Test-Path -LiteralPath $reportDirectory)) {
            New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
        }
        Add-Content `
            -LiteralPath $TimingReportPath `
            -Value (($lines -join [Environment]::NewLine) + [Environment]::NewLine)
    }
    if ($RawTimingReportPath) {
        $rawDirectory = Split-Path -Parent $RawTimingReportPath
        if ($rawDirectory -and -not (Test-Path -LiteralPath $rawDirectory)) {
            New-Item -ItemType Directory -Force -Path $rawDirectory | Out-Null
        }
        $timings | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $RawTimingReportPath -Encoding utf8NoBOM
    }
}

function Assert-OperationBudget {
    $slow = @($timings | Where-Object Status -EQ 'failed')
    if ($slow.Count -eq 0) {
        return
    }

    $details = ($slow | ForEach-Object {
            "$($_.Provider) $($_.Command) ($($_.CacheState)) observed $(Format-ElapsedSecond $_.RawSeconds)s; budget $(Format-ElapsedSecond $_.Budget)s"
        }) -join '; '
    throw "Luna CLI performance budget exceeded after report: $details."
}

function Assert-ProviderSource {
    param(
        [Parameter(Mandatory)]
        [string]$WorkspaceDirectory,
        [Parameter(Mandatory)]
        [string]$Provider
    )

    $configurationPath = Join-Path $WorkspaceDirectory 'lunapack.yml'
    $configuration = Get-Content -LiteralPath $configurationPath -Raw
    $names = @([regex]::Matches(
        $configuration,
        '(?m)^\s+(?:-\s+)?name:\s*(?<value>\S+)\s*$'
    ) | ForEach-Object { $_.Groups['value'].Value })
    $types = @([regex]::Matches(
        $configuration,
        '(?m)^\s+type:\s*(?<value>\S+)\s*$'
    ) | ForEach-Object { $_.Groups['value'].Value })
    $expectedName = $providerSourceNames[$Provider]
    $expectedType = if ($Provider -eq 'Git') { 'git' } else { 'oci' }
    if ($names.Count -ne 1 -or $names[0] -ne $expectedName) {
        throw "[$Provider] workspace source isolation failed; expected only '$expectedName' but found '$($names -join ', ')'."
    }
    if ($types.Count -ne 1 -or $types[0] -ne $expectedType) {
        throw "[$Provider] workspace source isolation failed; expected type '$expectedType' but found '$($types -join ', ')'."
    }
}

function Assert-NoConfiguredSource {
    param(
        [Parameter(Mandatory)]
        [string]$WorkspaceDirectory,
        [Parameter(Mandatory)]
        [string]$Provider
    )

    $configuration = Get-Content -LiteralPath (Join-Path $WorkspaceDirectory 'lunapack.yml') -Raw
    if ($configuration -match '(?m)^\s+(?:-\s+)?name:\s*') {
        throw "[$Provider] sources were not removed before the next provider phase."
    }
}

function Assert-ProviderCatalog {
    param(
        [Parameter(Mandatory)]
        [string]$Json,
        [Parameter(Mandatory)]
        [string]$Provider
    )

    $document = $Json | ConvertFrom-Json -ErrorAction Stop
    $packs = @($document.result.packs)
    if ($packs.Count -eq 0) {
        throw "[$Provider] catalog JSON contained no packs."
    }
    $expectedSource = $providerSourceNames[$Provider]
    $wrongSources = @($packs | Where-Object sourceName -NE $expectedSource)
    if ($wrongSources.Count -ne 0) {
        throw "[$Provider] catalog used another source: $($wrongSources.sourceName -join ', ')."
    }
    foreach ($version in @('1.0.0', '1.1.0', '2.0.0')) {
        if (@($packs | Where-Object { $_.id -ceq 'lunapack-testing' -and $_.version -ceq $version }).Count -ne 1) {
            throw "[$Provider] expected exactly one lunapack-testing@$version from '$expectedSource'."
        }
    }
}

function Invoke-CatalogAndLifecycle {
    param(
        [Parameter(Mandatory)]
        [string]$Provider,
        [Parameter(Mandatory)]
        [string]$WorkspaceDirectory,
        [hashtable]$PublishedManifestDigests
    )

    # OCI discovery already materializes and warms all recent release tags; Git discovery is metadata-only.
    $materializationCacheState = if ($Provider -eq 'OCI') { 'hit' } else { 'miss' }
    $initialCatalog = Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('discover', '--allow-draft', '--versions', '10', '--format', 'json') `
        -Phase 'catalog-initial' `
        -CacheState miss `
        -Quiet
    Assert-ProviderCatalog -Json $initialCatalog.Output -Provider $Provider

    $subsequentCatalog = Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('discover', '--allow-draft', '--versions', '10', '--format', 'json') `
        -Phase 'catalog-repeat' `
        -CacheState hit `
        -Quiet
    Assert-ProviderCatalog -Json $subsequentCatalog.Output -Provider $Provider

    $search = Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('search', 'luna', '--allow-draft', '--versions', '10', '--format', 'json') `
        -Phase 'catalog-search' `
        -CacheState hit `
        -Quiet
    Assert-ProviderCatalog -Json $search.Output -Provider $Provider

    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('validate', 'lunapack-testing@1.0.0') `
        -Phase 'catalog-validation' `
        -CacheState hit | Out-Null
    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('inspect', 'lunapack-testing@1.0.0') `
        -Phase 'catalog-inspection' `
        -CacheState hit | Out-Null
    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @(
            'install',
            'lunapack-testing@1.0.0',
            '--parameter',
            'projectName=Sanity Check',
            '--parameter',
            'includeOptional=true',
            '--parameter',
            'profile=full',
            '--parameter',
            'features=docs',
            '--parameter',
            'features=ci',
            '--parameter',
            'features=scripts',
            '--scripts',
            'skip'
        ) `
        -Phase 'materialization-install' `
        -CacheState $materializationCacheState | Out-Null
    $readme = Join-Path $WorkspaceDirectory '.lunapack-testing/README.md'
    $guide = Join-Path $WorkspaceDirectory '.lunapack-testing/GUIDE.md'
    if ((Get-Content -LiteralPath $readme -TotalCount 1) -cne '# Sanity Check') {
        throw "[$Provider] install did not render the requested project name."
    }
    if ($Provider -eq 'OCI') {
        Assert-OciLockPublication `
            -WorkspaceDirectory $WorkspaceDirectory `
            -Version '1.0.0' `
            -ManifestDigest $PublishedManifestDigests['1.0.0']
    }
    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('audit') `
        -Phase 'lifecycle-audit-installed' `
        -CacheState not-applicable | Out-Null
    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('outdated') `
        -Phase 'source-freshness' `
        -CacheState network | Out-Null
    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('update', 'lunapack-testing', '--scripts', 'skip') `
        -Phase 'materialization-update' `
        -CacheState $materializationCacheState | Out-Null
    if ((Test-Path -LiteralPath $readme) -or
        -not (Select-String -LiteralPath $guide -SimpleMatch 'Updated to `lunapack-testing` 2.0.0' -CaseSensitive -Quiet)) {
        throw "[$Provider] update did not replace the installed README with the 2.0.0 guide."
    }
    if ($Provider -eq 'OCI') {
        Assert-OciLockPublication `
            -WorkspaceDirectory $WorkspaceDirectory `
            -Version '2.0.0' `
            -ManifestDigest $PublishedManifestDigests['2.0.0']
    }
    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('audit') `
        -Phase 'lifecycle-audit-updated' `
        -CacheState not-applicable | Out-Null
    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('uninstall', 'lunapack-testing', '--scripts', 'skip') `
        -Phase 'materialization-uninstall' `
        -CacheState hit | Out-Null
    if (Test-Path -LiteralPath $guide) {
        throw "[$Provider] uninstall left the managed guide in the workspace."
    }
    Invoke-Luna `
        -Provider $Provider `
        -WorkingDirectory $WorkspaceDirectory `
        -Arguments @('audit') `
        -Phase 'lifecycle-audit-removed' `
        -CacheState not-applicable | Out-Null
}

function Assert-OciLockPublication {
    param(
        [Parameter(Mandatory)]
        [string]$WorkspaceDirectory,
        [Parameter(Mandatory)]
        [string]$Version,
        [Parameter(Mandatory)]
        [string]$ManifestDigest
    )

    $lockPath = Join-Path $WorkspaceDirectory 'lunapack-lock.yml'
    $lock = Get-Content -LiteralPath $lockPath -Raw
    $expectedValues = @(
        'repository: sanity/lunapack-testing',
        "tag: $Version",
        "manifestDigest: $ManifestDigest"
    )
    foreach ($expected in $expectedValues) {
        if (-not $lock.Contains($expected, [System.StringComparison]::Ordinal)) {
            throw "OCI publication verification failed for $Version; lock file did not contain '$expected'."
        }
    }
}

function Publish-OciSanityPack {
    param(
        [Parameter(Mandatory)]
        [string]$WorkspaceDirectory,
        [Parameter(Mandatory)]
        [uri]$RegistryUrl
    )

    $publishRoot = Join-Path $WorkspaceDirectory 'publish'
    New-Item -ItemType Directory -Force -Path $publishRoot | Out-Null
    $digests = @{}
    foreach ($version in @('1.0.0', '1.1.0', '2.0.0')) {
        $sourcePack = Join-Path $repositoryRoot "projects/packs/lunapack/testing/$version"
        $destinationPack = Join-Path $publishRoot $version
        Copy-Item -LiteralPath $sourcePack -Destination $destinationPack -Recurse
        $result = Invoke-Luna `
            -Provider OCI `
            -WorkingDirectory $WorkspaceDirectory `
            -Arguments @('publish', "publish/$version", '--target', 'sanity-oci') `
            -Phase 'publication' `
            -CacheState network
        $publicationOutput = ConvertTo-PlainText $result.Output
        $expectedReference = "$($RegistryUrl.Authority)/sanity/lunapack-testing:$version"
        if (-not $publicationOutput.Contains($expectedReference, [System.StringComparison]::Ordinal)) {
            throw "Luna publication did not report expected OCI reference '$expectedReference'."
        }
        $publication = [regex]::Match(
            $publicationOutput,
            'manifest\s+(?<digest>sha256:[0-9a-f]{64})\)\s*\.'
        )
        if (-not $publication.Success) {
            throw "Luna publication did not report a manifest digest for lunapack-testing@$version."
        }
        $digests[$version] = $publication.Groups['digest'].Value
    }
    return $digests
}

if ($TimingBudgetSelfTest) {
    $gates = @(
        [pscustomobject]@{ Provider = 'Git'; Tier = 'Cached'; CacheState = 'hit' },
        [pscustomobject]@{ Provider = 'Git'; Tier = 'Network'; CacheState = 'miss' },
        [pscustomobject]@{ Provider = 'OCI'; Tier = 'Cached'; CacheState = 'hit' },
        [pscustomobject]@{ Provider = 'OCI'; Tier = 'Network'; CacheState = 'network' }
    )
    foreach ($disabledGate in $gates) {
        $budgets = @{
            Git = @{ Cached = 10.0; Network = 20.0 }
            OCI = @{ Cached = 30.0; Network = 40.0 }
        }
        $budgets[$disabledGate.Provider][$disabledGate.Tier] = 0.0
        $budget = Get-Budget `
            -Provider $disabledGate.Provider `
            -CacheState $disabledGate.CacheState
        if ($budget -ne 0) {
            throw "Timing self-test did not disable $($disabledGate.Provider) $($disabledGate.Tier)."
        }
        if ((Get-TimingStatus -ExitCode 0 -ElapsedSeconds 999 -Budget $budget) -ne 'disabled') {
            throw "Timing self-test gated disabled $($disabledGate.Provider) $($disabledGate.Tier)."
        }
        foreach ($otherGate in $gates | Where-Object {
                $_.Provider -ne $disabledGate.Provider -or $_.Tier -ne $disabledGate.Tier
            }) {
            $otherBudget = Get-Budget `
                -Provider $otherGate.Provider `
                -CacheState $otherGate.CacheState
            if ($otherBudget -eq 0) {
                throw "Timing self-test disabled unrelated $($otherGate.Provider) $($otherGate.Tier)."
            }
        }
    }
    $timings.Add([pscustomobject]@{
            Provider   = 'OCI'
            Command    = 'install'
            CacheState = 'miss'
            RawSeconds = 2.0
            Budget     = 1.0
            Status     = 'failed'
        })
    try {
        Assert-OperationBudget
        throw 'Timing self-test did not assert an enabled budget overrun.'
    }
    catch {
        foreach ($expectedText in @('OCI', 'install', 'miss', '2.000000', '1.000000')) {
            if (-not $_.Exception.Message.Contains($expectedText)) {
                throw "Timing self-test failure message omitted '$expectedText'."
            }
        }
    }
    Write-Information 'CLI sanity timing budget self-test passed.' -InformationAction Continue
    return
}

$failure = $null
try {
    $sanityProfilePath = Join-Path $workspacePath 'profile'
    New-Item -ItemType Directory -Force `
        -Path $workspacePath, $gitWorkspacePath, $ociWorkspacePath, $sanityProfilePath |
        Out-Null
    [System.Environment]::SetEnvironmentVariable(
        $userProfileEnvironmentVariable,
        $sanityProfilePath,
        [System.EnvironmentVariableTarget]::Process
    )

    # Warm one native executable launch before measuring either provider.
    Invoke-Luna `
        -Provider Git `
        -WorkingDirectory $workspacePath `
        -Arguments @('--version') `
        -Phase warmup `
        -Untimed | Out-Null

    Invoke-Luna `
        -Provider Git `
        -WorkingDirectory $gitWorkspacePath `
        -Arguments @('init') `
        -Phase setup `
        -Untimed | Out-Null
    Invoke-Luna `
        -Provider Git `
        -WorkingDirectory $gitWorkspacePath `
        -Arguments @('config', 'set', 'discover.only-composites', 'false', '--local') `
        -Phase setup `
        -Untimed | Out-Null
    Invoke-Luna `
        -Provider Git `
        -WorkingDirectory $gitWorkspacePath `
        -Arguments @('config', 'set', 'search.only-composites', 'false', '--local') `
        -Phase setup `
        -Untimed | Out-Null
    Invoke-Luna `
        -Provider Git `
        -WorkingDirectory $gitWorkspacePath `
        -Arguments @(
            'sources',
            'add',
            'github',
            'sanity-git',
            'lunarisdigitalsolutions/lunapack',
            '--ref',
            $SourceRef,
            '--path',
            'projects/packs'
        ) `
        -Phase setup `
        -Untimed | Out-Null
    Invoke-Luna `
        -Provider Git `
        -WorkingDirectory $gitWorkspacePath `
        -Arguments @('sources', 'list') `
        -Phase setup `
        -Untimed | Out-Null
    Assert-ProviderSource -WorkspaceDirectory $gitWorkspacePath -Provider Git
    Invoke-CatalogAndLifecycle -Provider Git -WorkspaceDirectory $gitWorkspacePath
    Invoke-Luna `
        -Provider Git `
        -WorkingDirectory $gitWorkspacePath `
        -Arguments @('sources', 'rm', 'sanity-git') `
        -Phase teardown `
        -Untimed | Out-Null
    Assert-NoConfiguredSource -WorkspaceDirectory $gitWorkspacePath -Provider Git

    $providedRegistryValues = @(
        @(
            $OciRegistryUrl,
            $OciTestCaCertificate,
            $OciRegistryStateDirectory
        ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    )
    if ($providedRegistryValues.Count -ne 0 -and $providedRegistryValues.Count -ne 3) {
        throw 'OciRegistryUrl, OciTestCaCertificate, and OciRegistryStateDirectory must be provided together.'
    }

    if ($providedRegistryValues.Count -eq 0) {
        $registryState = & $startRegistryScript `
            -FixtureDirectory (Join-Path $workspacePath 'oci-registry')
        $OciRegistryUrl = $registryState.RegistryUrl
        $OciTestCaCertificate = $registryState.CaCertificatePath
        $OciRegistryStateDirectory = $registryState.StateDirectory
    }
    $registryUri = [uri]$OciRegistryUrl
    if ($registryUri.Scheme -ne 'https' -or $registryUri.Host -ne '127.0.0.1') {
        throw "Local OCI registry must use generated HTTPS on IPv4 loopback: $OciRegistryUrl"
    }
    if (-not (Test-Path -LiteralPath $OciTestCaCertificate -PathType Leaf)) {
        throw "OCI test CA certificate is missing: $OciTestCaCertificate"
    }
    [System.Environment]::SetEnvironmentVariable(
        $testCaEnvironmentVariable,
        $OciTestCaCertificate,
        [System.EnvironmentVariableTarget]::Process
    )

    Invoke-Luna `
        -Provider OCI `
        -WorkingDirectory $ociWorkspacePath `
        -Arguments @('init') `
        -Phase setup `
        -Untimed | Out-Null
    Invoke-Luna `
        -Provider OCI `
        -WorkingDirectory $ociWorkspacePath `
        -Arguments @('config', 'set', 'discover.only-composites', 'false', '--local') `
        -Phase setup `
        -Untimed | Out-Null
    Invoke-Luna `
        -Provider OCI `
        -WorkingDirectory $ociWorkspacePath `
        -Arguments @('config', 'set', 'search.only-composites', 'false', '--local') `
        -Phase setup `
        -Untimed | Out-Null
    Invoke-Luna `
        -Provider OCI `
        -WorkingDirectory $ociWorkspacePath `
        -Arguments @(
            'sources',
            'add',
            'oci',
            'sanity-oci',
            $OciRegistryUrl,
            '--path',
            'sanity'
        ) `
        -Phase setup `
        -Untimed | Out-Null
    Invoke-Luna `
        -Provider OCI `
        -WorkingDirectory $ociWorkspacePath `
        -Arguments @('sources', 'list') `
        -Phase setup `
        -Untimed | Out-Null
    Assert-ProviderSource -WorkspaceDirectory $ociWorkspacePath -Provider OCI

    $publishedDigests = Publish-OciSanityPack `
        -WorkspaceDirectory $ociWorkspacePath `
        -RegistryUrl $registryUri
    Invoke-CatalogAndLifecycle `
        -Provider OCI `
        -WorkspaceDirectory $ociWorkspacePath `
        -PublishedManifestDigests $publishedDigests
}
catch {
    $failure = $_
    if (-not [string]::IsNullOrWhiteSpace($OciRegistryStateDirectory)) {
        foreach ($logName in @('registry-stdout.log', 'registry-stderr.log')) {
            $logPath = Join-Path $OciRegistryStateDirectory $logName
            if (Test-Path -LiteralPath $logPath -PathType Leaf) {
                $log = Get-Content -LiteralPath $logPath -Raw -ErrorAction SilentlyContinue
                if (-not [string]::IsNullOrWhiteSpace($log)) {
                    Write-Warning "$logName`:$([Environment]::NewLine)$log"
                }
            }
        }
    }
}
finally {
    [System.Environment]::SetEnvironmentVariable(
        $testCaEnvironmentVariable,
        $previousTestCa,
        [System.EnvironmentVariableTarget]::Process
    )
    [System.Environment]::SetEnvironmentVariable(
        $userProfileEnvironmentVariable,
        $previousUserProfile,
        [System.EnvironmentVariableTarget]::Process
    )
    if (-not [string]::IsNullOrWhiteSpace($OciRegistryStateDirectory)) {
        try {
            & $stopRegistryScript -StateDirectory $OciRegistryStateDirectory
        }
        catch {
            if ($null -eq $failure) {
                $failure = $_
            }
            else {
                Write-Warning "OCI registry cleanup also failed: $($_.Exception.Message)"
            }
        }
    }
    try {
        Write-TimingReport
    }
    catch {
        if ($null -eq $failure) {
            $failure = $_
        }
        else {
            Write-Warning "Timing report also failed: $($_.Exception.Message)"
        }
    }
    if ($removeWorkspace -and (Test-Path -LiteralPath $workspacePath)) {
        try {
            Remove-Item -LiteralPath $workspacePath -Recurse -Force
        }
        catch {
            if ($null -eq $failure) {
                $failure = $_
            }
            else {
                Write-Warning "Workspace cleanup also failed: $($_.Exception.Message)"
            }
        }
    }
}

if ($null -ne $failure) {
    throw $failure
}
Assert-OperationBudget
