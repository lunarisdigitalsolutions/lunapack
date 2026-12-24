#Requires -PSEdition Core
#Requires -Version 7.4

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

Every failure, including unreadable input and an unexpected error, is reported
as plain text and ends with exit code 1.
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
# build.ps1 and test.ps1 run this script in their session. A failing dotnet call
# must reach the checks below even when the caller turns native exit codes into
# terminating errors.
$PSNativeCommandUseErrorActionPreference = $false

$compilerPackage = 'Microsoft.DotNet.ILCompiler'
$linkerPackage = 'Microsoft.NET.ILLink.Tasks'
$runtimeCompilerPattern = '\Aruntime\.[A-Za-z0-9_-]+\.Microsoft\.DotNet\.ILCompiler\z'
$aotPackagePattern = 'ILCompiler|ILLink'
$sdkVersionPattern = '\A\d+\.\d+\.\d+(-[0-9A-Za-z.+-]+)?\z'
$evaluatedValuePattern = '\A[0-9A-Za-z.+-]+\z'
$problems = [System.Collections.Generic.List[string]]::new()
# Set once global.json names a valid SDK version. The recovery steps need it.
$requestedSdk = ''

# global.json, the lock file and the dotnet output are untrusted text. Control
# characters are replaced so that one value stays on one line. The GitHub
# Actions runner accepts a legacy "##[command]" anywhere in a line, so every
# occurrence is broken up.
function ConvertTo-SafeText {
    param([AllowNull()][string]$Text)

    "$Text".Replace("`t", ' ') -replace '[\p{Cc}\p{Cf}\u2028\u2029]', '?' -replace '##\[', '# #['
}

# No line may start a "::command::" either. The runner ignores leading
# whitespace when it looks for one.
function Write-Line {
    param([AllowEmptyString()][string]$Text = '')

    Write-Host ((ConvertTo-SafeText $Text) -replace '^(\s*)::', '$1| ::')
}

function Write-ErrorAnnotation {
    param([string]$Message)

    if ($env:GITHUB_ACTIONS -ne 'true') {
        return
    }

    $data = (ConvertTo-SafeText $Message).Replace('%', '%25').Replace("`r", '%0D').Replace("`n", '%0A')
    Write-Host "::error title=.NET SDK alignment::$data"
}

function Invoke-Dotnet {
    param([string[]]$Arguments)

    $standardOutput = [System.Collections.Generic.List[string]]::new()
    $output = [System.Collections.Generic.List[string]]::new()
    $global:LASTEXITCODE = 0
    try {
        & $DotnetCommand @Arguments 2>&1 | ForEach-Object {
            $isError = $_ -is [System.Management.Automation.ErrorRecord]
            foreach ($line in "$_" -split '\r?\n') {
                $output.Add($line)
                if (-not $isError) {
                    $standardOutput.Add($line)
                }
            }
        }
    }
    catch [System.Management.Automation.CommandNotFoundException] {
        return [PSCustomObject]@{
            ExitCode       = 127
            Output         = @("The '$DotnetCommand' command was not found.")
            StandardOutput = @()
        }
    }

    [PSCustomObject]@{
        ExitCode       = $LASTEXITCODE
        Output         = $output.ToArray()
        StandardOutput = $standardOutput.ToArray()
    }
}

# Reads the JSON object that dotnet msbuild -getProperty/-getItem prints, even
# when a banner or a warning surrounds it.
function ConvertFrom-EvaluationOutput {
    param([string[]]$Lines)

    $ends = @(for ($index = $Lines.Count - 1; $index -ge 0; $index--) {
            if ($Lines[$index].TrimEnd().EndsWith('}')) { $index }
        })
    for ($start = 0; $start -lt $Lines.Count; $start++) {
        if (-not $Lines[$start].TrimStart().StartsWith('{')) {
            continue
        }

        foreach ($end in $ends) {
            if ($end -lt $start) {
                break
            }

            try {
                $value = ($Lines[$start..$end] -join "`n") | ConvertFrom-Json -AsHashtable -ErrorAction Stop
            }
            catch {
                continue
            }

            if ($value -is [System.Collections.IDictionary]) {
                return $value
            }
        }
    }

    $null
}

function Read-JsonObject {
    param([string]$Path, [string]$Name)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Required file not found: $Name"
    }

    try {
        $value = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable -ErrorAction Stop
    }
    catch {
        throw "$Name is not valid JSON: $($_.Exception.Message)"
    }

    if ($value -isnot [System.Collections.IDictionary]) {
        throw "$Name must contain a JSON object."
    }

    $value
}

function Get-MemberValue {
    param($Source, [string]$Name)

    if ($Source -is [System.Collections.IDictionary] -and $Source.Contains($Name)) {
        return $Source[$Name]
    }

    $null
}

function Write-Remediation {
    # Without a valid pin there is no SDK to name in the steps below.
    if (-not $requestedSdk) {
        Write-Line
        Write-Line 'Details: docs/internal/development/build-lock-files.md'
        return
    }

    $channel = if ($requestedSdk -match '^(\d+\.\d+)\.') { $Matches[1] } else { '' }
    $lines = @(
        ''
        "If you did not intend to change the SDK, install .NET SDK $requestedSdk, the version pinned in global.json, and retry:"
        "  Installers:       https://dotnet.microsoft.com/download/dotnet/$channel"
        '  Other ways:       docs/internal/development/build-lock-files.md#install-the-pinned-sdk'
        '  Installed SDKs:   dotnet --list-sdks'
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
    $lines | ForEach-Object { Write-Line $_ }
}

function Complete-Check {
    if ($problems.Count -eq 0) {
        Write-Line
        Write-Line 'The selected .NET SDK, global.json and the Native AOT lock entries are aligned.'
        exit 0
    }

    Write-Line
    Write-Line 'The .NET SDK alignment check failed:'
    foreach ($problem in $problems) {
        Write-Line "  - $problem"
        Write-ErrorAnnotation $problem
    }
    Write-Remediation
    exit 1
}

# Every failure leaves through Complete-Check. A throw statement below states an
# expected problem. Any other error is unexpected and names its line.
trap {
    $exception = $_.Exception
    $expected = $exception -is [System.Management.Automation.RuntimeException] -and $exception.WasThrownFromThrowStatement
    $problems.Add($(if ($expected) {
                $exception.Message
            }
            else {
                "Unexpected error at line $($_.InvocationInfo.ScriptLineNumber): $($exception.Message)"
            }))
    Complete-Check
}

if (-not (Test-Path -LiteralPath $RepositoryRoot -PathType Container)) {
    throw "Repository root not found: $RepositoryRoot"
}
$RepositoryRoot = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$globalJsonPath = Join-Path $RepositoryRoot 'global.json'
$projectFullPath = Join-Path $RepositoryRoot $ProjectPath
$lockRelativePath = (Join-Path (Split-Path -Parent $ProjectPath) 'packages.lock.json') -replace '\\', '/'
$lockPath = Join-Path $RepositoryRoot $lockRelativePath

$sdkSettings = Get-MemberValue (Read-JsonObject -Path $globalJsonPath -Name 'global.json') 'sdk'
$pinnedSdk = [string](Get-MemberValue $sdkSettings 'version')
$rollForward = [string](Get-MemberValue $sdkSettings 'rollForward')
if ([string]::IsNullOrWhiteSpace($pinnedSdk)) {
    throw 'global.json does not set sdk.version.'
}
if ($pinnedSdk -notmatch $sdkVersionPattern) {
    throw "global.json sets sdk.version to '$pinnedSdk', which is not an SDK version."
}
$requestedSdk = $pinnedSdk

if (-not (Test-Path -LiteralPath $projectFullPath -PathType Leaf)) {
    throw "Required file not found: $ProjectPath"
}
$lock = Read-JsonObject -Path $lockPath -Name $lockRelativePath
$targets = Get-MemberValue $lock 'dependencies'
if ($targets -isnot [System.Collections.IDictionary]) {
    throw "$lockRelativePath has no 'dependencies' object."
}

Write-Line '.NET SDK alignment'
Write-Line "  global.json SDK:    $requestedSdk (rollForward: $(if ($rollForward) { $rollForward } else { 'not set' }))"

# The dotnet host reads the rollForward value without regard to case.
if ($rollForward -ne 'disable') {
    $problems.Add('global.json must set sdk.rollForward to "disable" so that only the pinned SDK is selected.')
}

Push-Location -LiteralPath $RepositoryRoot
try {
    $versionResult = Invoke-Dotnet -Arguments @('--version')
    $selectedSdk = if ($versionResult.ExitCode -eq 0) {
        $versionResult.StandardOutput |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_ -match $sdkVersionPattern } |
            Select-Object -Last 1
    }
    if (-not $selectedSdk) {
        Write-Line '  Selected SDK:       none'
        $versionResult.Output | ForEach-Object { Write-Line "    $_" }
        $problems.Add("The dotnet host did not select an SDK for this repository. global.json requires exactly $requestedSdk.")
        Complete-Check
    }

    Write-Line "  Selected SDK:       $selectedSdk"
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
        $evaluation.Output | ForEach-Object { Write-Line "    $_" }
        throw "Could not evaluate $ProjectPath with SDK $selectedSdk (exit code $($evaluation.ExitCode))."
    }
}
finally {
    Pop-Location
}

$project = ConvertFrom-EvaluationOutput -Lines $evaluation.StandardOutput
$targetFramework = [string](Get-MemberValue (Get-MemberValue $project 'Properties') 'TargetFramework')
$knownPacks = Get-MemberValue $project 'Items'
if ($targetFramework -notmatch $evaluatedValuePattern -or $knownPacks -isnot [System.Collections.IDictionary]) {
    $evaluation.Output | Select-Object -First 20 | ForEach-Object { Write-Line "    $_" }
    throw "Could not read the evaluation of $ProjectPath with SDK $selectedSdk. The first output lines are shown above."
}

$impliedVersions = @{}
foreach ($pack in @(
        @{ Package = $compilerPackage; Item = 'KnownILCompilerPack'; Metadata = 'ILCompilerPackVersion' }
        @{ Package = $linkerPackage; Item = 'KnownILLinkPack'; Metadata = 'ILLinkPackVersion' }
    )) {
    $known = @(
        Get-MemberValue $knownPacks $pack.Item |
            Where-Object { (Get-MemberValue $_ 'TargetFramework') -eq $targetFramework }
    )
    $version = if ($known.Count -eq 1) { [string](Get-MemberValue $known[0] $pack.Metadata) } else { '' }
    if ($version -notmatch $evaluatedValuePattern) {
        throw "SDK $selectedSdk does not declare one $($pack.Item) version for $targetFramework."
    }
    $impliedVersions[$pack.Package] = $version
}

Write-Line "  Target framework:   $targetFramework"
Write-Line "  SDK implies:        $compilerPackage $($impliedVersions[$compilerPackage])"
Write-Line "                      $linkerPackage $($impliedVersions[$linkerPackage])"
Write-Line "  Lock file:          $lockRelativePath"

# NuGet package IDs are case-insensitive, and so are these comparisons.
$seenPackages = @{}
$staleEntries = [System.Collections.Generic.List[string]]::new()
$unknownEntries = [System.Collections.Generic.List[string]]::new()
foreach ($target in @($targets.Keys | Sort-Object)) {
    $targetText = ConvertTo-SafeText $target
    $packages = $targets[$target]
    if ($packages -isnot [System.Collections.IDictionary]) {
        throw "$lockRelativePath does not record an object for the target '$targetText'."
    }

    foreach ($package in @($packages.Keys | Sort-Object)) {
        $expected = if ($package -eq $compilerPackage -or $package -match $runtimeCompilerPattern) {
            $impliedVersions[$compilerPackage]
        }
        elseif ($package -eq $linkerPackage) {
            $impliedVersions[$linkerPackage]
        }
        elseif ($package -match $aotPackagePattern) {
            $unknownEntries.Add("$targetText $package")
            Write-Line ("    {0,-22} {1,-48} {2}" -f $targetText, (ConvertTo-SafeText $package), 'not recognised')
            continue
        }
        else {
            continue
        }

        $entry = $packages[$package]
        $requested = [string](Get-MemberValue $entry 'requested')
        $resolved = [string](Get-MemberValue $entry 'resolved')
        $seenPackages[$package] = $true
        $mismatches = @(
            if ($resolved -cne $expected) { "resolved $resolved" }
            if ($requested -and $requested -cne "[$expected, )") { "requested $requested" }
        )
        $state = if ($mismatches.Count -eq 0) { 'ok' } else { "expected $expected" }
        $recorded = if ($requested) { "$requested -> $resolved" } else { $resolved }
        Write-Line ("    {0,-22} {1,-48} {2,-22} {3}" -f $targetText, $package, (ConvertTo-SafeText $recorded), $state)
        if ($mismatches.Count -gt 0) {
            $staleEntries.Add("$targetText $package")
        }
    }
}

if ($unknownEntries.Count -gt 0) {
    $problems.Add("$lockRelativePath records $($unknownEntries.Count) package entries that look like Native AOT packages but have an ID this check does not know (marked 'not recognised' above; first: $($unknownEntries[0])).")
}

if ($staleEntries.Count -gt 0) {
    $problems.Add("$lockRelativePath records $($staleEntries.Count) Native AOT package entries that SDK $selectedSdk does not request (marked 'expected' above; first: $($staleEntries[0])).")
}

foreach ($package in @($compilerPackage, $linkerPackage)) {
    if (-not $seenPackages.ContainsKey($package)) {
        $problems.Add("$lockRelativePath records no $package entry, but SDK $selectedSdk implies $($impliedVersions[$package]).")
    }
}

Complete-Check
