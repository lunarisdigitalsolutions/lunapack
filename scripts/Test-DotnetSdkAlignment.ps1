#Requires -PSEdition Core

<#
.SYNOPSIS
Checks that the selected .NET SDK matches global.json and the Native AOT lock entries.

.DESCRIPTION
The SDK chooses the versions of the implicit Native AOT packages
(Microsoft.DotNet.ILCompiler, its runtime.<rid> packages, and
Microsoft.NET.ILLink.Tasks). A different SDK patch therefore requests versions
that the committed packages.lock.json does not record, and a locked restore
fails with NU1004.

This check reports the SDK requested by global.json, the SDK the dotnet host
selects, the package versions that SDK implies, and the versions recorded for
every target in the lock file. It changes nothing. It exits with 1 and prints
how to install the pinned SDK or refresh the locks deliberately when they
diverge. It complements locked restore and does not replace it.
#>
[CmdletBinding()]
param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$ProjectPath = 'projects/cli/src/Lunapack.Cli/Lunapack.Cli.csproj',
    [string]$SolutionPath = 'projects/cli/src/Lunapack.slnx',
    [string]$DotnetCommand = 'dotnet'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$compilerPackage = 'Microsoft.DotNet.ILCompiler'
$linkerPackage = 'Microsoft.NET.ILLink.Tasks'
$runtimeCompilerPattern = '^runtime\.[^.]+\.Microsoft\.DotNet\.ILCompiler$'
$problems = [System.Collections.Generic.List[string]]::new()

function Invoke-Dotnet {
    param([string[]]$Arguments)

    $global:LASTEXITCODE = 0
    try {
        $output = @(& $DotnetCommand @Arguments 2>&1 | ForEach-Object { "$_" })
    }
    catch [System.Management.Automation.CommandNotFoundException] {
        return [PSCustomObject]@{ ExitCode = 127; Output = @("The '$DotnetCommand' command was not found.") }
    }

    [PSCustomObject]@{ ExitCode = $LASTEXITCODE; Output = $output }
}

function Get-MemberValue {
    param($Source, [string]$Name)

    if ($Source -is [System.Collections.IDictionary] -and $Source.Contains($Name)) {
        return $Source[$Name]
    }

    $null
}

function Write-Remediation {
    param([string]$RequestedSdk)

    $channel = if ($RequestedSdk -match '^(\d+\.\d+)\.') { $Matches[1] } else { '' }
    $lines = @(
        ''
        "If you did not intend to change the SDK, install .NET SDK $RequestedSdk, the version pinned in global.json, and retry:"
        '  PowerShell:  ./dotnet-install.ps1 -JSonFile global.json   (script: https://dot.net/v1/dotnet-install.ps1)'
        '  Bash:        ./dotnet-install.sh --jsonfile global.json   (script: https://dot.net/v1/dotnet-install.sh)'
        "  Installers:  https://dotnet.microsoft.com/download/dotnet/$channel"
        ''
        'To move to another SDK deliberately, change the pin and the locks in one commit:'
        '  1. Set sdk.version in global.json to the new SDK and keep "rollForward": "disable".'
        "  2. dotnet restore $SolutionPath --force-evaluate"
        '  3. pwsh ./scripts/Test-DotnetSdkAlignment.ps1'
        "  4. dotnet restore $SolutionPath --locked-mode"
        '  5. Commit global.json and every changed packages.lock.json together.'
        ''
        'Details: docs/internal/development/build-lock-files.md'
    )
    $lines | ForEach-Object { Write-Host $_ }
}

function Complete-Check {
    param([string]$RequestedSdk)

    if ($problems.Count -eq 0) {
        Write-Host ''
        Write-Host 'The selected .NET SDK, global.json and the Native AOT lock entries are aligned.'
        exit 0
    }

    Write-Host ''
    Write-Host 'The .NET SDK selection and the committed NuGet lock files diverge:'
    foreach ($problem in $problems) {
        Write-Host "  - $problem"
        if ($env:GITHUB_ACTIONS -eq 'true') {
            Write-Host "::error title=.NET SDK alignment::$problem"
        }
    }
    Write-Remediation -RequestedSdk $RequestedSdk
    exit 1
}

$RepositoryRoot = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$globalJsonPath = Join-Path $RepositoryRoot 'global.json'
$projectFullPath = Join-Path $RepositoryRoot $ProjectPath
$lockRelativePath = (Join-Path (Split-Path -Parent $ProjectPath) 'packages.lock.json') -replace '\\', '/'
$lockPath = Join-Path $RepositoryRoot $lockRelativePath

foreach ($requiredPath in @($globalJsonPath, $projectFullPath, $lockPath)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Required file not found: $requiredPath"
    }
}

$globalJson = Get-Content -LiteralPath $globalJsonPath -Raw | ConvertFrom-Json -AsHashtable
$sdkSettings = Get-MemberValue $globalJson 'sdk'
$requestedSdk = [string](Get-MemberValue $sdkSettings 'version')
$rollForward = [string](Get-MemberValue $sdkSettings 'rollForward')
if ([string]::IsNullOrWhiteSpace($requestedSdk)) {
    throw "global.json does not set sdk.version: $globalJsonPath"
}

Write-Host '.NET SDK alignment'
Write-Host "  global.json SDK:    $requestedSdk (rollForward: $(if ($rollForward) { $rollForward } else { 'not set' }))"

if ($rollForward -cne 'disable') {
    $problems.Add('global.json must set sdk.rollForward to "disable" so that only the pinned SDK is selected.')
}

Push-Location -LiteralPath $RepositoryRoot
try {
    $versionResult = Invoke-Dotnet -Arguments @('--version')
    if ($versionResult.ExitCode -ne 0) {
        Write-Host '  Selected SDK:       none'
        $versionResult.Output | ForEach-Object { Write-Host "    $_" }
        $problems.Add("The dotnet host did not select an SDK for this repository. global.json requires exactly $requestedSdk.")
        Complete-Check -RequestedSdk $requestedSdk
    }

    $selectedSdk = "$($versionResult.Output | Select-Object -Last 1)".Trim()
    Write-Host "  Selected SDK:       $selectedSdk"
    if ($selectedSdk -cne $requestedSdk) {
        $problems.Add("The selected SDK $selectedSdk differs from the SDK $requestedSdk pinned in global.json.")
    }

    $evaluation = Invoke-Dotnet -Arguments @(
        'msbuild'
        $projectFullPath
        '-nologo'
        '-getProperty:TargetFramework'
        '-getItem:KnownILCompilerPack'
        '-getItem:KnownILLinkPack'
    )
    if ($evaluation.ExitCode -ne 0) {
        $evaluation.Output | ForEach-Object { Write-Host "    $_" }
        throw "Could not evaluate $ProjectPath with SDK $selectedSdk (exit code $($evaluation.ExitCode))."
    }
}
finally {
    Pop-Location
}

$project = ($evaluation.Output -join "`n") | ConvertFrom-Json -AsHashtable
$targetFramework = [string]$project['Properties']['TargetFramework']
$impliedVersions = @{}
foreach ($pack in @(
        @{ Package = $compilerPackage; Item = 'KnownILCompilerPack'; Metadata = 'ILCompilerPackVersion' }
        @{ Package = $linkerPackage; Item = 'KnownILLinkPack'; Metadata = 'ILLinkPackVersion' }
    )) {
    $known = @($project['Items'][$pack.Item] | Where-Object { $_['TargetFramework'] -eq $targetFramework })
    if ($known.Count -ne 1 -or [string]::IsNullOrWhiteSpace($known[0][$pack.Metadata])) {
        throw "SDK $selectedSdk does not declare one $($pack.Item) version for $targetFramework."
    }
    $impliedVersions[$pack.Package] = [string]$known[0][$pack.Metadata]
}

Write-Host "  Target framework:   $targetFramework"
Write-Host "  SDK implies:        $compilerPackage $($impliedVersions[$compilerPackage])"
Write-Host "                      $linkerPackage $($impliedVersions[$linkerPackage])"
Write-Host "  Lock file:          $lockRelativePath"

$lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json -AsHashtable
$targets = Get-MemberValue $lock 'dependencies'
$seenPackages = @{}
$staleEntries = [System.Collections.Generic.List[string]]::new()
foreach ($target in @($targets.Keys | Sort-Object)) {
    foreach ($package in @($targets[$target].Keys | Sort-Object)) {
        $expected = if ($package -ceq $compilerPackage -or $package -cmatch $runtimeCompilerPattern) {
            $impliedVersions[$compilerPackage]
        }
        elseif ($package -ceq $linkerPackage) {
            $impliedVersions[$linkerPackage]
        }
        else {
            continue
        }

        $entry = $targets[$target][$package]
        $requested = [string](Get-MemberValue $entry 'requested')
        $resolved = [string](Get-MemberValue $entry 'resolved')
        $seenPackages[$package] = $true
        $mismatches = @(
            if ($resolved -cne $expected) { "resolved $resolved" }
            if ($requested -and $requested -cne "[$expected, )") { "requested $requested" }
        )
        $state = if ($mismatches.Count -eq 0) { 'ok' } else { "expected $expected" }
        $recorded = if ($requested) { "$requested -> $resolved" } else { $resolved }
        Write-Host ("    {0,-22} {1,-48} {2,-22} {3}" -f $target, $package, $recorded, $state)
        if ($mismatches.Count -gt 0) {
            $staleEntries.Add("$target $package")
        }
    }
}

if ($staleEntries.Count -gt 0) {
    $problems.Add("$lockRelativePath records $($staleEntries.Count) Native AOT package entries that SDK $selectedSdk does not request (marked 'expected' above; first: $($staleEntries[0])).")
}

foreach ($package in @($compilerPackage, $linkerPackage)) {
    if (-not $seenPackages.ContainsKey($package)) {
        $problems.Add("$lockRelativePath records no $package entry, but SDK $selectedSdk implies $($impliedVersions[$package]).")
    }
}

Complete-Check -RequestedSdk $requestedSdk
