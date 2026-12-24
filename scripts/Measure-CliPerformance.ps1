#Requires -PSEdition Core

<#
.SYNOPSIS
Measures a published native Luna CLI against deterministic local fixtures.

.DESCRIPTION
Generates local catalog, composite, Git and OCI fixtures, then records wall
time, peak memory, Git process counts and OCI registry requests for startup,
discovery, install, dry-run and audit commands. Cold and warm samples are kept
apart. Every measured command runs with its own profile, caches and workspace.

The script only observes the CLI from the outside. Git processes are counted
with GIT_TRACE2_EVENT and OCI requests with the access log of the local Zot
fixture. A metric that cannot be captured that way is reported as unavailable.

Every operation gets its cold sample before any warm sample is taken, so the
counters, which need one sample, are complete even when a time budget cuts the
warm samples short. The result file is rewritten while the run progresses.

Results are report-only. No timing or counter is asserted, and a measured
command that fails is recorded in the result without changing the exit code.
Only a failure of the harness itself, such as a fixture that cannot be created,
exits with an error. See docs/internal/development/performance-benchmarks.md.
#>
[CmdletBinding(DefaultParameterSetName = 'Measure')]
param(
    [Parameter(ParameterSetName = 'Measure')]
    [string]$LunaPath = 'luna',

    [Parameter(ParameterSetName = 'Measure')]
    [Parameter(ParameterSetName = 'Fixture')]
    [string]$Workspace = (Join-Path ([System.IO.Path]::GetTempPath()) "luna-benchmark-$([guid]::NewGuid().ToString('N'))"),

    [Parameter(ParameterSetName = 'Measure')]
    [Parameter(ParameterSetName = 'Fixture')]
    [ValidateRange(1, 10000)]
    [int[]]$Tiers = @(10, 100, 1000),

    # Warm samples per measurement.
    [Parameter(ParameterSetName = 'Measure')]
    [ValidateRange(1, 1000)]
    [int]$Samples = 5,


    [Parameter(ParameterSetName = 'Measure')]
    [Parameter(ParameterSetName = 'Fixture')]
    [ValidateRange(1, 99)]
    [int]$OciTags = 25,

    [Parameter(ParameterSetName = 'Measure')]
    [ValidateSet('startup', 'local-catalog', 'composite', 'git-catalog', 'git-external', 'oci-tags')]
    [string[]]$Scenarios = @('startup', 'local-catalog', 'composite', 'git-catalog', 'git-external', 'oci-tags'),

    [Parameter(ParameterSetName = 'Measure')]
    [string]$ResultPath,

    # After this many seconds no command starts and a running one is stopped, so
    # a slow runner still produces a result. Zero means no limit.
    [Parameter(ParameterSetName = 'Measure')]
    [ValidateRange(0, 86400)]
    [int]$TimeBudgetSeconds = 0,

    # A command that runs longer than this is stopped and recorded as timed out.
    [Parameter(ParameterSetName = 'Measure')]
    [ValidateRange(1, 86400)]
    [int]$CommandTimeoutSeconds = 600,

    [Parameter(ParameterSetName = 'Measure')]
    [switch]$KeepWorkspace,

    # Generates the fixtures only and writes their identity as JSON.
    [Parameter(ParameterSetName = 'Fixture', Mandatory)]
    [switch]$FixtureOnly,

    # Prints the Git counters for a GIT_TRACE2_EVENT directory as JSON.
    [Parameter(ParameterSetName = 'ParseTrace', Mandatory)]
    [string]$ParseTrace2Directory,

    # Prints the OCI request counters for a Zot log file as JSON.
    [Parameter(ParameterSetName = 'ParseRegistryLog', Mandatory)]
    [string]$ParseRegistryLog,

    # Checks the statistics and both parsers against built-in samples.
    [Parameter(ParameterSetName = 'SelfTest', Mandatory)]
    [switch]$SelfTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$schemaVersion = 1
$invariantCulture = [System.Globalization.CultureInfo]::InvariantCulture
$utf8 = [System.Text.UTF8Encoding]::new($false)
$markerRepository = 'lunapack-benchmark-marker'
$loopbackHost = 'benchmark.invalid'
# The Git commands with which Luna reaches a provider.
$gitProviderCommands = @('fetch', 'ls-remote')
$isWindowsHost = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
    [System.Runtime.InteropServices.OSPlatform]::Windows
)
$isMacHost = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
    [System.Runtime.InteropServices.OSPlatform]::OSX
)

$totalTime = [System.Diagnostics.Stopwatch]::StartNew()

# Seconds left of the time budget; infinite without one.
function Get-RemainingSeconds {
    if ($TimeBudgetSeconds -le 0) {
        return [double]::PositiveInfinity
    }
    return $TimeBudgetSeconds - $totalTime.Elapsed.TotalSeconds
}

# Seconds to wait for the local registry to answer: half of what is left of the
# time budget, within the 5 to 60 seconds the registry script accepts.
function Get-RegistryReadinessTimeoutSeconds {
    param(
        [Parameter(Mandatory)]
        [double]$RemainingSeconds
    )

    # Without a budget the remaining time is infinite. The limits are doubles
    # so that PowerShell does not pick the Int32 overloads, which cannot take it.
    return [int][math]::Max(5.0, [math]::Min(60.0, [math]::Floor($RemainingSeconds / 2)))
}

#region Statistics

function Get-Median {
    param([double[]]$Values)

    $sorted = @($Values | Sort-Object)
    if ($sorted.Count -eq 0) {
        return $null
    }
    $middle = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 1) {
        return [double]$sorted[$middle]
    }
    return ([double]$sorted[$middle - 1] + [double]$sorted[$middle]) / 2
}

# n, extremes, mean, median, median absolute deviation and coefficient of variation.
# MAD is not scaled. CV uses the sample standard deviation and needs two samples.
function Get-SampleStatistics {
    param(
        [AllowEmptyCollection()]
        [double[]]$Values
    )

    if ($null -eq $Values -or $Values.Count -eq 0) {
        return $null
    }
    $count = $Values.Count
    $mean = ($Values | Measure-Object -Average).Average
    $median = Get-Median -Values $Values
    $deviations = [double[]]@($Values | ForEach-Object { [math]::Abs($_ - $median) })
    $coefficient = $null
    if ($count -ge 2 -and $mean -ne 0) {
        $sumOfSquares = 0.0
        foreach ($value in $Values) {
            $sumOfSquares += ($value - $mean) * ($value - $mean)
        }
        $coefficient = [math]::Sqrt($sumOfSquares / ($count - 1)) / $mean
    }
    return [ordered]@{
        n      = $count
        min    = ($Values | Measure-Object -Minimum).Minimum
        max    = ($Values | Measure-Object -Maximum).Maximum
        mean   = $mean
        median = $median
        mad    = Get-Median -Values $deviations
        cv     = $coefficient
        values = [double[]]$Values
    }
}

#endregion

#region Log text

# The line of a command's output that names the error, chosen the same way as
# failureLine in compare-results.mjs.
function Get-FailureLine {
    param(
        [AllowEmptyString()]
        [string]$Message
    )

    $lines = [string[]]@($Message -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($lines.Count -eq 0) {
        return ''
    }
    $selected = $lines[-1]
    for ($index = 0; $index -lt $lines.Count; $index++) {
        if ($lines[$index] -match '^(error|fatal)\b') {
            # Luna wraps long errors, so the lines after the first belong to it.
            $selected = $lines[$index..($lines.Count - 1)] -join ' '
            break
        }
    }
    return $selected.Substring(0, [math]::Min(300, $selected.Length))
}

# One line for the log from text the harness did not write, such as command
# output. A GitHub runner reads '::name::' at the start of a line and '##[name]'
# anywhere in it as a workflow command, so line breaks, other control
# characters and both markers are taken out.
function ConvertTo-LogText {
    param(
        [AllowEmptyString()]
        [string]$Text
    )

    $line = ($Text -replace '[\x00-\x1f\x7f-\x9f\u2028\u2029]+', ' ').Replace('##[', '## [').Trim()
    return $line -replace '^::', ': :'
}

# What happened and the line that names the error, as one log line. The whole
# text stays in the result file.
function Get-LogSummary {
    param(
        [AllowEmptyString()]
        [string]$Message
    )

    $first = [string](@($Message -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ }) | Select-Object -First 1)
    $first = $first.Substring(0, [math]::Min(300, $first.Length))
    $named = Get-FailureLine -Message $Message
    if ($first.Contains($named)) {
        return ConvertTo-LogText -Text $first
    }
    return ConvertTo-LogText -Text "$first [...] $named"
}

#endregion

#region Counters

function Add-Count {
    param(
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Counters,
        [Parameter(Mandatory)]
        [string]$Name,
        [int]$Amount = 1
    )

    if ($Counters.Contains($Name)) {
        $Counters[$Name] = [int]$Counters[$Name] + $Amount
    }
    else {
        $Counters[$Name] = $Amount
    }
}

function ConvertTo-SortedCounters {
    param(
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Counters
    )

    $sorted = [ordered]@{}
    $names = [string[]]@($Counters.Keys)
    [array]::Sort($names, [System.StringComparer]::Ordinal)
    foreach ($name in $names) {
        $sorted[$name] = [int]$Counters[$name]
    }
    return $sorted
}

# Git writes one trace2 event file per process when GIT_TRACE2_EVENT names a
# directory. A session id without '/' belongs to a process Luna started itself;
# every '/' adds one level of Git starting Git.
function Get-GitTraceCounters {
    param(
        [Parameter(Mandatory)]
        [string]$Directory
    )

    $counters = @{
        'git.processes.direct'   = 0
        'git.processes.total'    = 0
        'git.provider.requests'  = 0
    }
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) {
        return ConvertTo-SortedCounters -Counters $counters
    }

    foreach ($file in [System.IO.Directory]::EnumerateFiles($Directory)) {
        $sessionId = $null
        $commandName = $null
        foreach ($line in [System.IO.File]::ReadAllLines($file)) {
            if ($null -eq $sessionId) {
                $match = [regex]::Match($line, '"sid":"(?<sid>[^"]+)"')
                if ($match.Success) {
                    $sessionId = $match.Groups['sid'].Value
                }
            }
            if ($line.Contains('"event":"cmd_name"')) {
                $match = [regex]::Match($line, '"name":"(?<name>[^"]+)"')
                if ($match.Success) {
                    $commandName = $match.Groups['name'].Value
                    break
                }
            }
        }
        if ($null -eq $sessionId) {
            continue
        }
        if ([string]::IsNullOrEmpty($commandName)) {
            $commandName = '_unnamed'
        }
        $commandName = $commandName -replace '[^A-Za-z0-9_-]', '_'

        Add-Count -Counters $counters -Name 'git.processes.total'
        Add-Count -Counters $counters -Name "git.command.$commandName"
        if (-not $sessionId.Contains('/')) {
            Add-Count -Counters $counters -Name 'git.processes.direct'
            Add-Count -Counters $counters -Name "git.direct.$commandName"
        }
        if ($gitProviderCommands -contains $commandName) {
            Add-Count -Counters $counters -Name 'git.provider.requests'
        }
    }
    return ConvertTo-SortedCounters -Counters $counters
}

function Get-OciRoute {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    $route = ($Path -split '\?', 2)[0]
    if ($route -eq '/v2' -or $route -eq '/v2/') {
        return 'base'
    }
    if ($route -eq '/v2/_catalog') {
        return 'catalog'
    }
    if ($route -match '/tags/list$') {
        return 'tags'
    }
    if ($route -match '/blobs/uploads(/|$)') {
        return 'uploads'
    }
    if ($route -match '/blobs/[^/]+$') {
        return 'blobs'
    }
    if ($route -match '/manifests/[^/]+$') {
        return 'manifests'
    }
    if ($route -match '/referrers/[^/]+$') {
        return 'referrers'
    }
    return 'other'
}

# Zot writes one JSON line with the message "HTTP API" per request at info level.
function Get-OciRequestCounters {
    param(
        [AllowEmptyCollection()]
        [AllowEmptyString()]
        [string[]]$Lines
    )

    $counters = @{ 'oci.requests.total' = 0 }
    foreach ($line in $Lines) {
        if ([string]::IsNullOrWhiteSpace($line) -or -not $line.Contains('"message":"HTTP API"')) {
            continue
        }
        $method = [regex]::Match($line, '"method":"(?<value>[A-Z]+)"')
        $path = [regex]::Match($line, '"path":"(?<value>[^"]*)"')
        $status = [regex]::Match($line, '"statusCode":(?<value>[0-9]{3})')
        if (-not ($method.Success -and $path.Success -and $status.Success)) {
            continue
        }
        if ($path.Groups['value'].Value.Contains("/$markerRepository/")) {
            continue
        }
        Add-Count -Counters $counters -Name 'oci.requests.total'
        Add-Count -Counters $counters -Name (
            "oci.{0}.{1}" -f $method.Groups['value'].Value, (Get-OciRoute -Path $path.Groups['value'].Value)
        )
        Add-Count -Counters $counters -Name "oci.status.$($status.Groups['value'].Value)"
    }
    return ConvertTo-SortedCounters -Counters $counters
}

# One value per counter when every sample agrees. A counter that differs between
# samples is reported with all of its values and makes the group unstable.
function Merge-SampleCounters {
    param(
        [AllowEmptyCollection()]
        [System.Collections.IDictionary[]]$Samples
    )

    $names = [System.Collections.Generic.SortedSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($sample in $Samples) {
        foreach ($name in $sample.Keys) {
            $null = $names.Add([string]$name)
        }
    }
    $values = [ordered]@{}
    $unstable = [ordered]@{}
    foreach ($name in $names) {
        $perSample = [int[]]@($Samples | ForEach-Object {
                if ($_.Contains($name)) { [int]$_[$name] } else { 0 }
            })
        $values[$name] = [int]($perSample | Measure-Object -Maximum).Maximum
        if (@($perSample | Select-Object -Unique).Count -gt 1) {
            $unstable[$name] = $perSample
        }
    }
    return [ordered]@{
        stable   = $unstable.Count -eq 0
        values   = $values
        unstable = $unstable
    }
}

#endregion

#region Fixtures

function Format-Index {
    param([int]$Value)
    return $Value.ToString('0000', $invariantCulture)
}

function Get-TextDigest {
    param(
        [Parameter(Mandatory)]
        [AllowEmptyString()]
        [string]$Text
    )

    $hash = [System.Security.Cryptography.SHA256]::HashData($utf8.GetBytes($Text))
    return 'sha256:' + [System.Convert]::ToHexString($hash).ToLowerInvariant()
}

# The digest covers relative paths and file content before machine-specific
# paths are filled in, so it is the same on every machine and operating system.
function Get-FileSetDigest {
    param(
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Files
    )

    $names = [string[]]@($Files.Keys)
    [array]::Sort($names, [System.StringComparer]::Ordinal)
    $builder = [System.Text.StringBuilder]::new()
    foreach ($name in $names) {
        $null = $builder.Append($name).Append([char]0).Append([string]$Files[$name]).Append([char]0)
    }
    return Get-TextDigest -Text $builder.ToString()
}

function Write-FileSet {
    param(
        [Parameter(Mandatory)]
        [string]$Root,
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Files
    )

    foreach ($name in $Files.Keys) {
        $path = Join-Path $Root $name
        $directory = Split-Path -Parent $path
        if (-not [System.IO.Directory]::Exists($directory)) {
            $null = [System.IO.Directory]::CreateDirectory($directory)
        }
        [System.IO.File]::WriteAllText($path, [string]$Files[$name], $utf8)
    }
}

function Get-PackHeader {
    param(
        [Parameter(Mandatory)]
        [string]$Id,
        [string]$Version = '1.0.0'
    )

    return @(
        "id: $Id"
        "name: Benchmark fixture $Id"
        "version: $Version"
        'license: MIT'
        'author: LunaPack Benchmarks'
        'description: Generated benchmark fixture. Not a real pack.'
    ) -join "`n"
}

# One pack whose single template directory renders $Tier targets.
function Get-TargetPackFiles {
    param(
        [Parameter(Mandatory)]
        [int]$Tier,
        [string]$Prefix = ''
    )

    $id = "bench-targets-$Tier"
    $files = [ordered]@{}
    $files["$Prefix$id/pack.yml"] = (Get-PackHeader -Id $id) + "`n" + (@(
            'parameters:'
            '  projectName:'
            '    type: string'
            '    default: Benchmark'
            'managedFiles:'
            '  - directory: templates'
            "    target: bench/targets-$Tier"
            '    template: true'
        ) -join "`n") + "`n"
    for ($index = 1; $index -le $Tier; $index++) {
        $number = Format-Index $index
        $files["$Prefix$id/templates/target-$number.md"] =
            "# {{ projectName }} target $number`n`nTarget $index of $Tier in the benchmark fixture.`n"
    }
    return $files
}

# A root whose eight children all reach the same two groups and four shared packs.
function Get-CompositeFiles {
    $files = [ordered]@{}
    $childCount = 8
    foreach ($shared in 1..4) {
        $id = "bench-shared-$shared"
        $files["$id/pack.yml"] = (Get-PackHeader -Id $id) + "`n" + (@(
                'managedFiles:'
                '  - source: files/shared.md'
                "    target: bench/composite/shared-$shared.md"
            ) -join "`n") + "`n"
        $files["$id/files/shared.md"] = "# Shared dependency $shared`n"
    }
    foreach ($group in @(@{ Name = 'a'; Members = 1, 2 }, @{ Name = 'b'; Members = 3, 4 })) {
        $id = "bench-group-$($group.Name)"
        $lines = @('packs:')
        foreach ($member in $group.Members) {
            $lines += "  - id: bench-shared-$member"
            $lines += '    version: 1.0.0'
        }
        $files["$id/pack.yml"] = (Get-PackHeader -Id $id) + "`n" + ($lines -join "`n") + "`n"
    }
    $rootLines = @('packs:')
    foreach ($child in 1..$childCount) {
        $leafId = "bench-leaf-$child"
        $files["$leafId/pack.yml"] = (Get-PackHeader -Id $leafId) + "`n" + (@(
                'managedFiles:'
                '  - source: files/leaf.md'
                "    target: bench/composite/leaf-$child.md"
            ) -join "`n") + "`n"
        $files["$leafId/files/leaf.md"] = "# Leaf $child`n"

        $childId = "bench-child-$child"
        $files["$childId/pack.yml"] = (Get-PackHeader -Id $childId) + "`n" + (@(
                'packs:'
                '  - id: bench-group-a'
                '    version: 1.0.0'
                '  - id: bench-group-b'
                '    version: 1.0.0'
                "  - id: $leafId"
                '    version: 1.0.0'
            ) -join "`n") + "`n"
        $rootLines += "  - id: $childId"
        $rootLines += '    version: 1.0.0'
    }
    $files['bench-composite-root/pack.yml'] =
        (Get-PackHeader -Id 'bench-composite-root') + "`n" + ($rootLines -join "`n") + "`n"
    return $files
}

function Get-ExternalRepositoryFiles {
    param(
        [Parameter(Mandatory)]
        [int]$Tier
    )

    $files = [ordered]@{}
    for ($index = 1; $index -le $Tier; $index++) {
        $number = Format-Index $index
        $files["standards/file-$number.txt"] = "External file $index of $Tier.`n"
    }
    return $files
}

function Get-ExternalPackFiles {
    param(
        [Parameter(Mandatory)]
        [int]$Tier
    )

    $id = "bench-external-$Tier"
    return [ordered]@{
        "$id/pack.yml" = (Get-PackHeader -Id $id) + "`n" + (@(
                'sources:'
                '  upstream:'
                '    type: git'
                "    url: 'ssh://$loopbackHost/git-external-$Tier'"
                '    ref: refs/heads/main'
                'managedFiles:'
                '  - source: upstream'
                "    glob: 'standards/**/*.txt'"
                "    target: bench/external-$Tier"
            ) -join "`n") + "`n"
    }
}

function Get-OciPackFiles {
    param(
        [Parameter(Mandatory)]
        [string]$Version
    )

    return [ordered]@{
        "$Version/pack.yml"            = (Get-PackHeader -Id 'bench-tags' -Version $Version) + "`n" + (@(
                'managedFiles:'
                '  - source: files/release.md'
                '    target: bench/tags/release.md'
                '  - source: files/notes.md'
                '    target: bench/tags/notes.md'
            ) -join "`n") + "`n"
        "$Version/files/release.md" = "# bench-tags $Version`n"
        "$Version/files/notes.md"   = "Release notes for $Version.`n"
    }
}

function Get-OciVersions {
    param([int]$Count)
    return @(for ($index = 0; $index -lt $Count; $index++) { "1.$index.0" })
}

function Invoke-FixtureGit {
    param(
        [Parameter(Mandatory)]
        [string]$Repository,
        [Parameter(Mandatory)]
        [string[]]$Arguments
    )

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new('git')
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('-C', $Repository) + $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }
    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $standardOutput = $process.StandardOutput.ReadToEndAsync()
        $standardError = $process.StandardError.ReadToEndAsync()
        $process.StandardInput.Close()
        # Like every command of the CLI, a Git command that hangs ends with the
        # time budget instead of with the timeout of the step.
        $remainingSeconds = Get-RemainingSeconds
        $exited = if ([double]::IsPositiveInfinity($remainingSeconds)) {
            $process.WaitForExit()
            $true
        }
        else {
            $process.WaitForExit([int][math]::Ceiling([math]::Max(0, $remainingSeconds) * 1000))
        }
        if (-not $exited) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "git $($Arguments -join ' ') in $Repository was stopped because the time budget is used up."
        }
        $output = $standardOutput.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) {
            throw "git $($Arguments -join ' ') failed in ${Repository}: $($standardError.GetAwaiter().GetResult())$output"
        }
        return $output
    }
    finally {
        $process.Dispose()
    }
}

# Author, committer and dates are fixed, so the commit id only depends on content.
function New-FixtureRepository {
    param(
        [Parameter(Mandatory)]
        [string]$Path,
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Files
    )

    $null = [System.IO.Directory]::CreateDirectory($Path)
    Write-FileSet -Root $Path -Files $Files
    $identity = @{
        GIT_AUTHOR_NAME     = 'LunaPack Benchmarks'
        GIT_AUTHOR_EMAIL    = 'benchmarks@lunapack.invalid'
        GIT_AUTHOR_DATE     = '2026-01-01T00:00:00+00:00'
        GIT_COMMITTER_NAME  = 'LunaPack Benchmarks'
        GIT_COMMITTER_EMAIL = 'benchmarks@lunapack.invalid'
        GIT_COMMITTER_DATE  = '2026-01-01T00:00:00+00:00'
    }
    $previous = @{}
    foreach ($name in $identity.Keys) {
        $previous[$name] = [System.Environment]::GetEnvironmentVariable($name)
        [System.Environment]::SetEnvironmentVariable($name, $identity[$name])
    }
    try {
        $null = Invoke-FixtureGit -Repository $Path -Arguments @(
            'init', '--quiet', '--initial-branch=main', '--object-format=sha1'
        )
        # Luna fetches external sources as a partial clone and asks for single
        # objects afterwards, as hosted Git servers allow.
        $null = Invoke-FixtureGit -Repository $Path -Arguments @('config', 'uploadpack.allowFilter', 'true')
        $null = Invoke-FixtureGit -Repository $Path -Arguments @('config', 'uploadpack.allowAnySHA1InWant', 'true')
        $null = Invoke-FixtureGit -Repository $Path -Arguments @('add', '--all')
        $null = Invoke-FixtureGit -Repository $Path -Arguments @(
            '-c', 'commit.gpgsign=false', 'commit', '--quiet', '--no-verify', '-m', 'Benchmark fixture'
        )
        return ([string](Invoke-FixtureGit -Repository $Path -Arguments @('rev-parse', 'HEAD'))).Trim()
    }
    finally {
        foreach ($name in $identity.Keys) {
            [System.Environment]::SetEnvironmentVariable($name, $previous[$name])
        }
    }
}

function New-BenchmarkFixtures {
    param(
        [Parameter(Mandatory)]
        [string]$Root,
        [Parameter(Mandatory)]
        [int[]]$FixtureTiers,
        [Parameter(Mandatory)]
        [int]$TagCount
    )

    $null = [System.IO.Directory]::CreateDirectory($Root)
    $components = [ordered]@{}
    $commits = [ordered]@{}
    $paths = @{
        LocalCatalog    = @{}
        ExternalCatalog = @{}
        Composite       = Join-Path $Root 'catalog-composite'
        GitCatalog      = Join-Path $Root 'git-catalog'
        OciPublish      = Join-Path $Root 'oci-publish'
    }

    $composite = Get-CompositeFiles
    Write-FileSet -Root $paths.Composite -Files $composite
    $components['composite'] = Get-FileSetDigest -Files $composite

    $gitCatalog = [ordered]@{}
    foreach ($tier in $FixtureTiers) {
        $targets = Get-TargetPackFiles -Tier $tier
        $paths.LocalCatalog[$tier] = Join-Path $Root "catalog-local-$tier"
        Write-FileSet -Root $paths.LocalCatalog[$tier] -Files $targets
        $components["local-catalog-$tier"] = Get-FileSetDigest -Files $targets

        # One digest per tier, so a run with other tiers still compares the shared ones.
        $catalogFiles = Get-TargetPackFiles -Tier $tier -Prefix 'packs/'
        foreach ($name in $catalogFiles.Keys) {
            $gitCatalog[$name] = $catalogFiles[$name]
        }
        $components["git-catalog-$tier"] = Get-FileSetDigest -Files $catalogFiles

        $repositoryFiles = Get-ExternalRepositoryFiles -Tier $tier
        $repositoryPath = Join-Path $Root "git-external-$tier"
        $commits["git-external-$tier"] = New-FixtureRepository -Path $repositoryPath -Files $repositoryFiles
        $components["git-external-$tier"] = Get-FileSetDigest -Files $repositoryFiles

        $externalPack = Get-ExternalPackFiles -Tier $tier
        $paths.ExternalCatalog[$tier] = Join-Path $Root "catalog-external-$tier"
        Write-FileSet -Root $paths.ExternalCatalog[$tier] -Files $externalPack
        $components["external-catalog-$tier"] = Get-FileSetDigest -Files $externalPack
    }
    $commits['git-catalog'] = New-FixtureRepository -Path $paths.GitCatalog -Files $gitCatalog

    $ociFiles = [ordered]@{}
    foreach ($version in Get-OciVersions -Count $TagCount) {
        $versionFiles = Get-OciPackFiles -Version $version
        foreach ($name in $versionFiles.Keys) {
            $ociFiles[$name] = $versionFiles[$name]
        }
    }
    Write-FileSet -Root $paths.OciPublish -Files $ociFiles
    $components['oci-tags'] = Get-FileSetDigest -Files $ociFiles

    $identity = [System.Text.StringBuilder]::new()
    foreach ($name in $components.Keys) {
        $null = $identity.Append($name).Append('=').Append($components[$name]).Append("`n")
    }
    foreach ($name in $commits.Keys) {
        $null = $identity.Append($name).Append('@').Append($commits[$name]).Append("`n")
    }
    return [pscustomobject]@{
        Paths    = $paths
        Identity = [ordered]@{
            digest     = Get-TextDigest -Text $identity.ToString()
            components = $components
            gitCommits = $commits
        }
    }
}

# Background maintenance would add detached processes that outlive the measured
# command. Line endings stay untouched so commit ids match on every platform.
function Write-IsolatedGitConfiguration {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    $null = [System.IO.Directory]::CreateDirectory((Split-Path -Parent $Path))
    $content = @(
        '[core]'
        "`tautocrlf = false"
        "`tsafecrlf = false"
        '[gc]'
        "`tauto = 0"
        '[maintenance]'
        "`tauto = false"
        '[init]'
        "`tdefaultBranch = main"
        '[advice]'
        "`tdetachedHead = false"
    ) -join "`n"
    [System.IO.File]::WriteAllText($Path, $content + "`n", $utf8)
}

# Luna lets Git fetch missing objects on its own only over HTTPS or SSH, which is
# how the per-file fetches of issue #142 happened. This stand-in for ssh starts
# git upload-pack on a fixture repository directly, so the external sources
# behave like a remote without a server, a key or a network.
function Write-LoopbackSshScript {
    param(
        [Parameter(Mandatory)]
        [string]$Path,
        [Parameter(Mandatory)]
        [string]$FixtureRoot
    )

    $root = $FixtureRoot.Replace('\', '/')
    foreach ($value in $root, $Path) {
        if ($value.IndexOfAny([char[]]@('"', '$', '`', "'")) -ge 0) {
            throw "The benchmark workspace path must not contain quotes, '`$' or backticks: $value"
        }
    }
    # Git calls: <script> <host> "git-upload-pack '/<repository>'"
    $content = @(
        '#!/bin/sh'
        'for command; do :; done'
        'repository=${command#"git-upload-pack ''/"}'
        'repository=${repository%"''"}'
        'case "$repository" in'
        '    *[!a-z0-9-]*) repository= ;;'
        '    git-external-[0-9]*) ;;'
        '    *) repository= ;;'
        'esac'
        'if [ -z "$repository" ]; then'
        '    echo "benchmark ssh stand-in: unexpected command: $command" >&2'
        '    exit 64'
        'fi'
        "exec git upload-pack `"$root/`$repository`""
    ) -join "`n"
    [System.IO.File]::WriteAllText($Path, $content + "`n", $utf8)
}

#endregion

#region Self-test and parser modes

function Assert-Equal {
    param(
        $Actual,
        $Expected,
        [Parameter(Mandatory)]
        [string]$Because
    )

    $actualText = ConvertTo-Json -InputObject $Actual -Compress -Depth 6
    $expectedText = ConvertTo-Json -InputObject $Expected -Compress -Depth 6
    if ($actualText -cne $expectedText) {
        throw "Benchmark self-test failed: $Because. Expected $expectedText, got $actualText."
    }
}

function Invoke-SelfTest {
    $statistics = Get-SampleStatistics -Values ([double[]]@(4, 1, 3, 2, 100))
    Assert-Equal $statistics.n 5 'sample count'
    Assert-Equal $statistics.min 1.0 'minimum'
    Assert-Equal $statistics.max 100.0 'maximum'
    Assert-Equal $statistics.median 3.0 'odd median'
    Assert-Equal $statistics.mad 1.0 'median absolute deviation ignores the outlier'
    Assert-Equal $statistics.mean 22.0 'mean'
    Assert-Equal ([math]::Round($statistics.cv, 6)) 1.982621 'coefficient of variation'
    $even = Get-SampleStatistics -Values ([double[]]@(1, 2, 3, 10))
    Assert-Equal $even.median 2.5 'even median'
    Assert-Equal $even.mad 1.0 'even median absolute deviation'
    $single = Get-SampleStatistics -Values ([double[]]@(7))
    Assert-Equal $single.cv $null 'one sample has no coefficient of variation'
    Assert-Equal $single.mad 0.0 'one sample has no deviation'
    Assert-Equal (Get-SampleStatistics -Values ([double[]]@())) $null 'no samples'

    # The self-test runs without a time budget, as a baseline refresh does.
    Assert-Equal (Get-RemainingSeconds) ([double]::PositiveInfinity) 'no time budget leaves infinite time'
    Assert-Equal (Get-RegistryReadinessTimeoutSeconds -RemainingSeconds (Get-RemainingSeconds)) 60 `
        'registry readiness timeout without a time budget'
    Assert-Equal (Get-RegistryReadinessTimeoutSeconds -RemainingSeconds 100) 50 'registry readiness timeout is half of the remaining budget'
    Assert-Equal (Get-RegistryReadinessTimeoutSeconds -RemainingSeconds 4) 5 'registry readiness timeout has a lower limit'
    Assert-Equal (Get-RegistryReadinessTimeoutSeconds -RemainingSeconds -3) 5 'registry readiness timeout with the budget used up'

    $traceDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "luna-benchmark-selftest-$([guid]::NewGuid().ToString('N'))"
    $null = [System.IO.Directory]::CreateDirectory($traceDirectory)
    try {
        $traces = [ordered]@{
            'a' = @(
                '{"event":"version","sid":"20260101T000000.000001Z-H1-P1","evt":"4"}'
                '{"event":"start","sid":"20260101T000000.000001Z-H1-P1","argv":["git","ls-tree","-r"]}'
                '{"event":"cmd_name","sid":"20260101T000000.000001Z-H1-P1","name":"ls-tree","hierarchy":"ls-tree"}'
            )
            'b' = @(
                '{"event":"version","sid":"20260101T000000.000001Z-H1-P1/20260101T000000.000002Z-H1-P2","evt":"4"}'
                '{"event":"cmd_name","sid":"20260101T000000.000001Z-H1-P1/20260101T000000.000002Z-H1-P2","name":"fetch","hierarchy":"ls-tree/fetch"}'
            )
            'c' = @(
                '{"event":"version","sid":"20260101T000000.000003Z-H1-P3","evt":"4"}'
                '{"event":"cmd_name","sid":"20260101T000000.000003Z-H1-P3","name":"fetch","hierarchy":"fetch"}'
            )
            'd' = @(
                '{"event":"version","sid":"20260101T000000.000003Z-H1-P3/20260101T000000.000004Z-H1-P4","evt":"4"}'
            )
            'e' = @('not json')
        }
        foreach ($name in $traces.Keys) {
            [System.IO.File]::WriteAllText(
                (Join-Path $traceDirectory $name),
                ($traces[$name] -join "`n") + "`n",
                $utf8
            )
        }
        Assert-Equal (Get-GitTraceCounters -Directory $traceDirectory) ([ordered]@{
                'git.command._unnamed'  = 1
                'git.command.fetch'     = 2
                'git.command.ls-tree'   = 1
                'git.direct.fetch'      = 1
                'git.direct.ls-tree'    = 1
                'git.processes.direct'  = 2
                'git.processes.total'   = 4
                'git.provider.requests' = 2
            }) 'trace2 counters'
    }
    finally {
        Remove-Item -LiteralPath $traceDirectory -Recurse -Force
    }

    $log = @(
        '{"level":"info","message":"HTTP API","method":"GET","path":"/v2/_catalog?n=100","statusCode":200}'
        '{"level":"info","message":"HTTP API","method":"GET","path":"/v2/bench/bench-tags/tags/list?n=100","statusCode":200}'
        '{"level":"info","message":"HTTP API","method":"GET","path":"/v2/bench/bench-tags/manifests/1.0.0","statusCode":200}'
        '{"level":"info","message":"HTTP API","method":"GET","path":"/v2/bench/bench-tags/blobs/sha256:0921","statusCode":200}'
        '{"level":"info","message":"HTTP API","method":"POST","path":"/v2/bench/bench-tags/blobs/uploads/","statusCode":202}'
        '{"level":"info","message":"HTTP API","method":"HEAD","path":"/v2/bench/bench-tags/manifests/9.9.9","statusCode":404}'
        "{`"level`":`"info`",`"message`":`"HTTP API`",`"method`":`"GET`",`"path`":`"/v2/$markerRepository/manifests/s1`",`"statusCode`":404}"
        '{"level":"info","message":"starting task"}'
        '{"level":"info","message":"HTTP API","method":"GET","path":"/v2/","statusCode":200}'
        ''
    )
    Assert-Equal (Get-OciRequestCounters -Lines $log) ([ordered]@{
            'oci.GET.base'       = 1
            'oci.GET.blobs'      = 1
            'oci.GET.catalog'    = 1
            'oci.GET.manifests'  = 1
            'oci.GET.tags'       = 1
            'oci.HEAD.manifests' = 1
            'oci.POST.uploads'   = 1
            'oci.requests.total' = 7
            'oci.status.200'     = 5
            'oci.status.202'     = 1
            'oci.status.404'     = 1
        }) 'OCI request counters'

    $merged = Merge-SampleCounters -Samples @(
        @{ 'git.command.fetch' = 2; 'git.processes.total' = 9 },
        @{ 'git.command.fetch' = 2; 'git.processes.total' = 11 }
    )
    Assert-Equal $merged.stable $false 'differing samples are unstable'
    Assert-Equal $merged.values ([ordered]@{ 'git.command.fetch' = 2; 'git.processes.total' = 11 }) 'merged counters keep the maximum'
    Assert-Equal $merged.unstable ([ordered]@{ 'git.processes.total' = @(9, 11) }) 'unstable counters keep every sample'

    $first = Get-FileSetDigest -Files (Get-TargetPackFiles -Tier 10)
    $second = Get-FileSetDigest -Files (Get-TargetPackFiles -Tier 10)
    Assert-Equal $first $second 'fixture content is deterministic'
    Assert-Equal (Get-TargetPackFiles -Tier 10).Count 11 'a tier renders one template per target'

    Write-Information 'CLI benchmark self-test passed.' -InformationAction Continue
}

if ($SelfTest) {
    Invoke-SelfTest
    return
}
if ($PSCmdlet.ParameterSetName -eq 'ParseTrace') {
    Get-GitTraceCounters -Directory $ParseTrace2Directory | ConvertTo-Json -Depth 4
    return
}
if ($PSCmdlet.ParameterSetName -eq 'ParseRegistryLog') {
    $logLines = [string[]]@([System.IO.File]::ReadAllLines($ParseRegistryLog))
    Get-OciRequestCounters -Lines $logLines | ConvertTo-Json -Depth 4
    return
}

#endregion

$workspacePath = [System.IO.Path]::GetFullPath($Workspace)
$removeWorkspace = -not $PSBoundParameters.ContainsKey('Workspace') -and -not $KeepWorkspace
$fixtureRoot = Join-Path $workspacePath 'fixtures'
$gitConfigurationPath = Join-Path $workspacePath 'gitconfig'
$loopbackSshPath = Join-Path $workspacePath 'loopback-ssh.sh'
$Tiers = [int[]]@($Tiers | Sort-Object -Unique)

$processEnvironment = @{
    GIT_CONFIG_GLOBAL   = $gitConfigurationPath
    GIT_CONFIG_NOSYSTEM = '1'
}
$previousProcessEnvironment = @{}
foreach ($name in $processEnvironment.Keys) {
    $previousProcessEnvironment[$name] = [System.Environment]::GetEnvironmentVariable($name)
}

function Restore-ProcessEnvironment {
    foreach ($name in $previousProcessEnvironment.Keys) {
        [System.Environment]::SetEnvironmentVariable($name, $previousProcessEnvironment[$name])
    }
}

if ($FixtureOnly) {
    if (Test-Path -LiteralPath $fixtureRoot) {
        throw "Fixture directory already exists: $fixtureRoot"
    }
    try {
        Write-IsolatedGitConfiguration -Path $gitConfigurationPath
        foreach ($name in $processEnvironment.Keys) {
            [System.Environment]::SetEnvironmentVariable($name, $processEnvironment[$name])
        }
        $fixtures = New-BenchmarkFixtures -Root $fixtureRoot -FixtureTiers $Tiers -TagCount $OciTags
        $fixtures.Identity | ConvertTo-Json -Depth 4
    }
    finally {
        Restore-ProcessEnvironment
    }
    return
}

#region Measurement

$lunaExecutable = (Get-Command $LunaPath -CommandType Application -ErrorAction Stop |
        Select-Object -First 1).Source
$startRegistryScript = Join-Path $PSScriptRoot 'Start-LocalOciRegistry.ps1'
$stopRegistryScript = Join-Path $PSScriptRoot 'Stop-LocalOciRegistry.ps1'
$operations = [System.Collections.Generic.List[object]]::new()
$environmentCounter = 0
$markerCounter = 0
$registry = $null
$registryClient = $null

$timeCommand = $null
$memoryMetric = [ordered]@{
    available = $false
    unit      = 'bytes'
    scope     = $null
    method    = $null
    reason    = $null
}
if ($isWindowsHost) {
    if ($null -eq ('Lunapack.CliBenchmark.ProcessMemory' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace Lunapack.CliBenchmark;

public static class ProcessMemory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
    }

    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(IntPtr process, out Counters counters, uint size);

    // Valid after the process has exited as long as its handle is still open.
    public static long GetPeakWorkingSet(IntPtr process)
    {
        var counters = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
        return GetProcessMemoryInfo(process, out counters, counters.Size)
            ? (long)counters.PeakWorkingSetSize.ToUInt64()
            : -1;
    }
}
'@ | Out-Null
    }
    $memoryMetric.available = $true
    $memoryMetric.scope = 'luna-process'
    $memoryMetric.method = 'GetProcessMemoryInfo PeakWorkingSetSize of the luna process; child processes are not included'
}
else {
    $timeCommand = if (Test-Path -LiteralPath '/usr/bin/time' -PathType Leaf) { '/usr/bin/time' } else { $null }
    if ($null -ne $timeCommand) {
        $memoryMetric.available = $true
        $memoryMetric.scope = 'largest-process-in-tree'
        $memoryMetric.method = if ($isMacHost) {
            '/usr/bin/time -l maximum resident set size; the largest single process among luna and the children it waited for'
        }
        else {
            '/usr/bin/time -v maximum resident set size; the largest single process among luna and the children it waited for'
        }
    }
    else {
        $memoryMetric.reason = '/usr/bin/time is not installed'
    }
}

function Get-TimeReportedPeakMemory {
    param(
        [Parameter(Mandatory)]
        [string]$ReportPath
    )

    if (-not (Test-Path -LiteralPath $ReportPath -PathType Leaf)) {
        return $null
    }
    $report = [System.IO.File]::ReadAllText($ReportPath)
    $gnu = [regex]::Match($report, 'Maximum resident set size \(kbytes\):\s*(?<value>[0-9]+)')
    if ($gnu.Success) {
        return [long]$gnu.Groups['value'].Value * 1024
    }
    $bsd = [regex]::Match($report, '(?m)^\s*(?<value>[0-9]+)\s+maximum resident set size')
    if ($bsd.Success) {
        return [long]$bsd.Groups['value'].Value
    }
    return $null
}

# A profile, home, caches and temporary directory that no other measurement uses.
function New-BenchEnvironment {
    $script:environmentCounter++
    $root = Join-Path $workspacePath ("e{0}" -f $script:environmentCounter.ToString('000', $invariantCulture))
    $homePath = Join-Path $root 'home'
    $variables = [ordered]@{
        LUNAPACK_USER_PROFILE = Join-Path $root 'profile'
        HOME                  = $homePath
        USERPROFILE           = $homePath
        LOCALAPPDATA          = Join-Path $homePath 'AppData/Local'
        APPDATA               = Join-Path $homePath 'AppData/Roaming'
        XDG_CACHE_HOME        = Join-Path $homePath '.cache'
        XDG_CONFIG_HOME       = Join-Path $homePath '.config'
        TMPDIR                = Join-Path $root 'tmp'
        TEMP                  = Join-Path $root 'tmp'
        TMP                   = Join-Path $root 'tmp'
        GIT_CONFIG_GLOBAL     = $gitConfigurationPath
        GIT_CONFIG_NOSYSTEM   = '1'
        # Git runs the stand-in through its own shell, on Windows too.
        GIT_SSH_COMMAND       = "sh '$($loopbackSshPath.Replace('\', '/'))'"
        GIT_SSH_VARIANT       = 'simple'
        NO_COLOR              = '1'
    }
    foreach ($name in 'LUNAPACK_USER_PROFILE', 'HOME', 'LOCALAPPDATA', 'APPDATA', 'XDG_CACHE_HOME', 'XDG_CONFIG_HOME', 'TMPDIR') {
        $null = [System.IO.Directory]::CreateDirectory($variables[$name])
    }
    if ($null -ne $script:registry) {
        $variables['LUNAPACK_OCI_TEST_CA_CERTIFICATE'] = $script:registry.CaCertificatePath
    }
    $environment = [pscustomobject]@{
        Root        = $root
        Workspace   = Join-Path $root 'ws'
        TraceRoot   = Join-Path $root 'trace'
        Variables   = $variables
        TraceNumber = 0
    }
    $null = [System.IO.Directory]::CreateDirectory($environment.Workspace)
    return $environment
}

function Remove-Directory {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }
    # Antivirus and indexers can hold a just-written file for a moment on Windows.
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try {
            Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction Stop
            return
        }
        catch {
            if ($attempt -eq 5) {
                Write-Warning "Unable to remove ${Path}: $(ConvertTo-LogText -Text $_.Exception.Message)"
                return
            }
            [System.Threading.Thread]::Sleep(200 * $attempt)
        }
    }
}


function Read-RegistryLog {
    param(
        [Parameter(Mandatory)]
        [long]$Offset
    )

    $stream = [System.IO.FileStream]::new(
        $script:registry.LogPath,
        [System.IO.FileMode]::Open,
        [System.IO.FileAccess]::Read,
        [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete
    )
    try {
        $null = $stream.Seek($Offset, [System.IO.SeekOrigin]::Begin)
        $reader = [System.IO.StreamReader]::new($stream, $utf8)
        return $reader.ReadToEnd()
    }
    finally {
        $stream.Dispose()
    }
}

# Marker requests carry no data, but like the CLI they only talk to a server
# whose certificate chains to the root generated for this registry and names
# the loopback address. No certificate store of the machine is consulted.
function New-FixtureTlsHandler {
    param(
        [Parameter(Mandatory)]
        [string]$CaCertificatePath
    )

    $policy = [System.Security.Cryptography.X509Certificates.X509ChainPolicy]::new()
    $policy.TrustMode = [System.Security.Cryptography.X509Certificates.X509ChainTrustMode]::CustomRootTrust
    $policy.RevocationMode = [System.Security.Cryptography.X509Certificates.X509RevocationMode]::NoCheck
    $policy.DisableCertificateDownloads = $true
    $policy.CustomTrustStore.ImportFromPemFile($CaCertificatePath)
    $handler = [System.Net.Http.SocketsHttpHandler]::new()
    $handler.SslOptions.CertificateChainPolicy = $policy
    return $handler
}

# Zot logs a request after answering it, so the log can trail the client by a
# moment. A marker request that has become visible in the log bounds what Zot
# logged before it. Two markers are sent and the second one is waited for: a
# line that Zot was still writing when it answered the first has the time of
# another request to land. Returns the log text from the offset up to the end
# of the second marker line, and the offset behind that line.
function Wait-RegistryMarker {
    param(
        [Parameter(Mandatory)]
        [long]$Offset
    )

    foreach ($number in 1, 2) {
        $script:markerCounter++
        $marker = "/v2/$markerRepository/manifests/s$($script:markerCounter)"
        $markerUri = [uri]::new([uri]$script:registry.RegistryUrl, $marker)
        for ($attempt = 1; ; $attempt++) {
            try {
                $script:registryClient.GetAsync($markerUri).GetAwaiter().GetResult().Dispose()
                break
            }
            catch {
                if ($attempt -ge 3) {
                    throw "The marker request to the OCI registry failed: $($_.Exception.GetBaseException().Message)"
                }
                [System.Threading.Thread]::Sleep(200)
            }
        }
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while ($true) {
        $text = Read-RegistryLog -Offset $Offset
        $markerIndex = $text.IndexOf("`"path`":`"$marker`"", [System.StringComparison]::Ordinal)
        if ($markerIndex -ge 0) {
            $lineEnd = $text.IndexOf("`n", $markerIndex)
            if ($lineEnd -ge 0) {
                $text = $text.Substring(0, $lineEnd + 1)
                return [pscustomobject]@{ Text = $text; End = $Offset + $utf8.GetByteCount($text) }
            }
        }
        if ([DateTime]::UtcNow -gt $deadline) {
            throw 'The OCI registry log did not record the marker request within 10 seconds.'
        }
        [System.Threading.Thread]::Sleep(5)
    }
}

function Invoke-LunaProcess {
    param(
        [Parameter(Mandatory)]
        $Environment,
        [Parameter(Mandatory)]
        [string[]]$Arguments,
        [switch]$Measure,
        # Splits the registry log around the command. Only OCI operations need it.
        [switch]$CountRegistryRequests
    )

    # A command stopped by the time budget is no failure: its sample is dropped
    # and the operation notes the stop. One stopped by the command timeout is
    # recorded as timed out.
    $remainingSeconds = Get-RemainingSeconds
    $budgetEndsFirst = $remainingSeconds -lt $CommandTimeoutSeconds
    $timeoutSeconds = [math]::Min([double]$CommandTimeoutSeconds, $remainingSeconds)
    if ($timeoutSeconds -le 0) {
        return [pscustomobject]@{
            ExitCode = $null; TimedOut = $false; OutOfBudget = $true; BudgetStopSeconds = $null
            Output = ''; Error = ''; Seconds = 0.0; PeakMemory = $null; Counters = $null
        }
    }

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.WorkingDirectory = $Environment.Workspace
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($name in $Environment.Variables.Keys) {
        $startInfo.Environment[$name] = [string]$Environment.Variables[$name]
    }
    $null = $startInfo.Environment.Remove('GIT_TRACE2_EVENT')

    $traceDirectory = $null
    $timeReport = $null
    $logOffset = $null
    if ($Measure) {
        $Environment.TraceNumber++
        $traceDirectory = Join-Path $Environment.TraceRoot $Environment.TraceNumber.ToString($invariantCulture)
        $null = [System.IO.Directory]::CreateDirectory($traceDirectory)
        $startInfo.Environment['GIT_TRACE2_EVENT'] = $traceDirectory
        if ($CountRegistryRequests -and $null -ne $script:registry) {
            # Requests of earlier setup commands end up in front of this marker.
            $logOffset = (Wait-RegistryMarker -Offset ([System.IO.FileInfo]::new($script:registry.LogPath).Length)).End
        }
    }
    if ($Measure -and $null -ne $timeCommand) {
        $timeReport = Join-Path $Environment.Root 'time-report.txt'
        $startInfo.FileName = $timeCommand
        $startInfo.ArgumentList.Add($(if ($isMacHost) { '-l' } else { '-v' }))
        $startInfo.ArgumentList.Add('-o')
        $startInfo.ArgumentList.Add($timeReport)
        $startInfo.ArgumentList.Add($lunaExecutable)
    }
    else {
        $startInfo.FileName = $lunaExecutable
    }
    foreach ($argument in $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $peakMemory = $null
    $exitCode = $null
    $timedOut = $false
    $output = ''
    $errorOutput = ''
    $started = $false
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        if (-not $process.Start()) {
            throw "Unable to start luna $($Arguments -join ' ')."
        }
        $started = $true
        # Keeps the handle open so the peak working set can be read after exit.
        $handle = $process.SafeHandle
        $standardOutput = $process.StandardOutput.ReadToEndAsync()
        $standardError = $process.StandardError.ReadToEndAsync()
        $process.StandardInput.Close()
        $timedOut = -not $process.WaitForExit([int][math]::Ceiling($timeoutSeconds * 1000))
        if ($timedOut) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $stopwatch.Stop()
        # A stopped command can leave a descendant behind that keeps a pipe open.
        if ([System.Threading.Tasks.Task]::WaitAll(@($standardOutput, $standardError), 5000)) {
            $output = $standardOutput.Result
            $errorOutput = $standardError.Result
        }
        if (-not $timedOut) {
            $exitCode = $process.ExitCode
            if ($Measure -and $isWindowsHost) {
                $peak = [Lunapack.CliBenchmark.ProcessMemory]::GetPeakWorkingSet($handle.DangerousGetHandle())
                if ($peak -ge 0) {
                    $peakMemory = $peak
                }
            }
        }
    }
    finally {
        # HasExited throws for a process that never started and would replace
        # the error that says why.
        if ($started -and -not $process.HasExited) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $process.Dispose()
    }

    $counters = $null
    if ($Measure) {
        if ($null -ne $timeReport) {
            if (-not $timedOut) {
                $peakMemory = Get-TimeReportedPeakMemory -ReportPath $timeReport
            }
            Remove-Item -LiteralPath $timeReport -Force -ErrorAction SilentlyContinue
        }
        # The trace files and the registry log exist for a failed command too.
        $counters = @{}
        $gitCounters = Get-GitTraceCounters -Directory $traceDirectory
        foreach ($name in $gitCounters.Keys) {
            $counters[$name] = $gitCounters[$name]
        }
        Remove-Directory -Path $traceDirectory
        if ($null -ne $logOffset) {
            $ociCounters = Get-OciRequestCounters -Lines (Wait-RegistryMarker -Offset $logOffset).Text.Split("`n")
            foreach ($name in $ociCounters.Keys) {
                $counters[$name] = $ociCounters[$name]
            }
        }
    }

    return [pscustomobject]@{
        ExitCode    = $exitCode
        TimedOut    = $timedOut -and -not $budgetEndsFirst
        OutOfBudget = $timedOut -and $budgetEndsFirst
        # Set when the budget ended while the command was running.
        BudgetStopSeconds = if ($timedOut -and $budgetEndsFirst) { $stopwatch.Elapsed.TotalSeconds } else { $null }
        Output      = $output
        Error       = $errorOutput
        Seconds     = $stopwatch.Elapsed.TotalSeconds
        PeakMemory  = $peakMemory
        Counters    = $counters
    }
}

function Get-CommandOutcome {
    param(
        [Parameter(Mandatory)]
        $Result
    )

    if ($Result.OutOfBudget) {
        return 'was stopped because the time budget is used up'
    }
    if ($Result.TimedOut) {
        return "was stopped after the command timeout of $CommandTimeoutSeconds seconds"
    }
    return "exited with code $($Result.ExitCode)"
}

function Invoke-LunaSetup {
    param(
        [Parameter(Mandatory)]
        $Environment,
        [Parameter(Mandatory)]
        [string[]]$Arguments
    )

    $result = Invoke-LunaProcess -Environment $Environment -Arguments $Arguments
    if ($result.TimedOut -or $result.OutOfBudget -or $result.ExitCode -ne 0) {
        $exception = [System.InvalidOperationException]::new(
            "Setup command 'luna $($Arguments -join ' ')' $(Get-CommandOutcome $result): $($result.Error)$($result.Output)"
        )
        $exception.Data['OutOfBudget'] = $result.OutOfBudget
        $exception.Data['BudgetStopSeconds'] = $result.BudgetStopSeconds
        $exception.Data['TimedOut'] = $result.TimedOut
        $exception.Data['ExitCode'] = $result.ExitCode
        throw $exception
    }
    return $result
}

function Initialize-BenchWorkspace {
    param(
        [Parameter(Mandatory)]
        $Environment,
        [Parameter(Mandatory)]
        $Definition
    )

    if (Test-Path -LiteralPath $Environment.Workspace) {
        Remove-Directory -Path $Environment.Workspace
    }
    $null = [System.IO.Directory]::CreateDirectory($Environment.Workspace)
    # Luna only reads local sources from inside the project directory.
    if (-not [string]::IsNullOrEmpty($Definition.Catalog)) {
        Copy-Item -LiteralPath $Definition.Catalog -Destination (Join-Path $Environment.Workspace 'catalog') -Recurse
    }
    foreach ($arguments in $Definition.Setup) {
        $null = Invoke-LunaSetup -Environment $Environment -Arguments $arguments
    }
}

function ConvertTo-SampleGroup {
    param(
        [AllowEmptyCollection()]
        [object[]]$Results
    )

    if ($Results.Count -eq 0) {
        return $null
    }
    $memory = [double[]]@($Results | Where-Object { $null -ne $_.PeakMemory } | ForEach-Object { [double]$_.PeakMemory })
    return [ordered]@{
        wallSeconds     = Get-SampleStatistics -Values ([double[]]@($Results | ForEach-Object { $_.Seconds }))
        peakMemoryBytes = Get-SampleStatistics -Values $memory
        counters        = Merge-SampleCounters -Samples @($Results | ForEach-Object { $_.Counters })
    }
}

function Set-OperationFailure {
    param(
        [Parameter(Mandatory)]
        $Operation,
        [Parameter(Mandatory)]
        [ValidateSet('harness', 'setup', 'cold', 'warm')]
        [string]$State,
        [Parameter(Mandatory)]
        [AllowEmptyString()]
        [string]$Message,
        [bool]$TimedOut,
        $ExitCode,
        $Counters
    )

    $text = $Message.Trim()
    if ($text.Length -gt 2000) {
        # The end of the output names the error.
        $text = $text.Substring($text.Length - 2000)
    }
    $Operation.Status = if ($TimedOut) { 'timed-out' } else { 'failed' }
    $Operation.Failure = [ordered]@{
        measurement = $Operation.Definition.Id
        state       = $State
        exitCode    = $ExitCode
        timedOut    = $TimedOut
        message     = $text
        counters    = if ($null -ne $Counters) { ConvertTo-SortedCounters -Counters $Counters } else { $null }
    }
    # The log gets one line without anything a runner could take for a
    # workflow command; the result file has the text.
    Write-Warning "[$($Operation.Definition.Id)] $State $($Operation.Status): $(Get-LogSummary -Message $text)"
    if ($null -ne $Operation.Environment -and -not $KeepWorkspace) {
        Remove-Directory -Path $Operation.Environment.Root
    }
}

# A command that hangs when little of the budget is left ends by the budget, not
# by the command timeout, and is no failure. The note keeps it visible.
function Set-BudgetStop {
    param(
        [Parameter(Mandatory)]
        $Operation,
        [Parameter(Mandatory)]
        [ValidateSet('setup', 'cold', 'warm')]
        [string]$State,
        # Null when the budget had ended before the command could start.
        [Nullable[double]]$Seconds
    )

    if ($null -eq $Seconds) {
        return
    }
    $Operation.BudgetStop = [ordered]@{ state = $State; seconds = [double]$Seconds }
    Write-Information ([string]::Format(
            $invariantCulture,
            '[{0}] {1} command stopped by the time budget after {2:F0}s.',
            $Operation.Definition.Id, $State, $Seconds
        )) -InformationAction Continue
}

# Takes one sample. A cold sample starts from a new profile, caches and workspace.
function Invoke-Sample {
    param(
        [Parameter(Mandatory)]
        $Operation,
        [Parameter(Mandatory)]
        [ValidateSet('cold', 'warm')]
        [string]$State
    )

    $definition = $Operation.Definition
    $Operation.Stopwatch.Start()
    try {
        try {
            if ($State -eq 'cold') {
                $Operation.Environment = New-BenchEnvironment
                Initialize-BenchWorkspace -Environment $Operation.Environment -Definition $definition
                foreach ($arguments in $definition.Prerequisites) {
                    $null = Invoke-LunaSetup -Environment $Operation.Environment -Arguments $arguments
                }
            }
            elseif ($definition.ResetWorkspace) {
                Initialize-BenchWorkspace -Environment $Operation.Environment -Definition $definition
            }
        }
        catch {
            if ($_.Exception.Data['OutOfBudget'] -eq $true) {
                Set-BudgetStop -Operation $Operation -State setup -Seconds $_.Exception.Data['BudgetStopSeconds']
                return
            }
            Set-OperationFailure -Operation $Operation -State setup -Message $_.Exception.Message `
                -TimedOut ($_.Exception.Data['TimedOut'] -eq $true) -ExitCode $_.Exception.Data['ExitCode']
            return
        }
        try {
            $result = Invoke-LunaProcess -Environment $Operation.Environment -Arguments $definition.Arguments `
                -Measure -CountRegistryRequests:($definition.Provider -eq 'oci')
        }
        catch {
            # The harness could not take this sample; the other operations still can.
            Set-OperationFailure -Operation $Operation -State harness -Message $_.Exception.Message
            return
        }
        if ($result.OutOfBudget) {
            Set-BudgetStop -Operation $Operation -State $State -Seconds $result.BudgetStopSeconds
            return
        }
        if ($result.TimedOut -or $result.ExitCode -ne 0) {
            Set-OperationFailure -Operation $Operation -State $State `
                -Message "$State sample $(Get-CommandOutcome $result): $($result.Error)$($result.Output)" `
                -TimedOut $result.TimedOut -ExitCode $result.ExitCode -Counters $result.Counters
            return
        }
        $Operation.Samples[$State].Add($result)
    }
    finally {
        $Operation.Stopwatch.Stop()
    }
}

function New-Operation {
    param(
        [Parameter(Mandatory)]
        $Definition
    )

    return [pscustomobject]@{
        Definition  = $Definition
        # pending, measuring, failed or timed-out
        Status      = 'pending'
        Environment = $null
        Samples     = @{
            cold = [System.Collections.Generic.List[object]]::new()
            warm = [System.Collections.Generic.List[object]]::new()
        }
        Failure     = $null
        BudgetStop  = $null
        Stopwatch   = [System.Diagnostics.Stopwatch]::new()
    }
}

function ConvertTo-Measurement {
    param(
        [Parameter(Mandatory)]
        $Operation
    )

    $definition = $Operation.Definition
    # Without a cold sample nothing was measured; with fewer samples than asked
    # for, the time budget ended first.
    $status = $Operation.Status
    if ($status -eq 'pending' -or ($status -eq 'measuring' -and $Operation.Samples.cold.Count -eq 0)) {
        $status = 'skipped'
    }
    elseif ($status -eq 'measuring') {
        $status = if ($Operation.Samples.warm.Count -ge $Samples) { 'completed' } else { 'partial' }
    }
    return [ordered]@{
        id             = $definition.Id
        scenario       = $definition.Scenario
        provider       = $definition.Provider
        operation      = $definition.Operation
        tier           = $definition.Tier
        arguments      = [string[]]$definition.Arguments
        status         = $status
        harnessSeconds = $Operation.Stopwatch.Elapsed.TotalSeconds
        budgetStop     = $Operation.BudgetStop
        cold           = ConvertTo-SampleGroup -Results $Operation.Samples.cold.ToArray()
        warm           = ConvertTo-SampleGroup -Results $Operation.Samples.warm.ToArray()
    }
}

function New-Definition {
    param(
        [Parameter(Mandatory)]
        [string]$Scenario,
        [Parameter(Mandatory)]
        [string]$Provider,
        [Parameter(Mandatory)]
        [string]$Operation,
        [Nullable[int]]$Tier,
        # A local catalog copied to <workspace>/catalog before the setup commands run.
        [string]$Catalog,
        [object[]]$Setup = @(),
        [object[]]$Prerequisites = @(),
        [Parameter(Mandatory)]
        [string[]]$Arguments,
        [switch]$ResetWorkspace
    )

    $id = if ($null -ne $Tier) { "$Scenario/t$Tier/$Operation" } else { "$Scenario/$Operation" }
    return [pscustomobject]@{
        Id             = $id
        Scenario       = $Scenario
        Provider       = $Provider
        Operation      = $Operation
        Tier           = $Tier
        Catalog        = $Catalog
        Setup          = $Setup
        Prerequisites  = $Prerequisites
        Arguments      = $Arguments
        ResetWorkspace = [bool]$ResetWorkspace
    }
}

# Without these, discovery and search list composite packs only.
function Get-BaseSetup {
    return @(
        , @('init')
        , @('config', 'set', 'discover.only-composites', 'false', '--local')
        , @('config', 'set', 'search.only-composites', 'false', '--local')
    )
}


function Get-Definitions {
    param(
        [Parameter(Mandatory)]
        $Fixtures
    )

    $definitions = [System.Collections.Generic.List[object]]::new()
    $discover = @('discover', '--allow-draft', '--versions', '10', '--format', 'json')
    $search = @('search', 'bench', '--allow-draft', '--versions', '10', '--format', 'json')
    $audit = @('audit', '--strict')
    $lifecycle = @('--scripts', 'skip', '--skip-instructions')

    if ($Scenarios -contains 'startup') {
        $definitions.Add((New-Definition -Scenario startup -Provider none -Operation version -Arguments @('--version')))
    }

    if ($Scenarios -contains 'local-catalog') {
        foreach ($tier in $Tiers) {
            $pack = "bench-targets-$tier"
            $setup = (Get-BaseSetup) + @(, @('sources', 'add', 'local', 'bench-local', 'catalog'))
            $install = @('install', $pack, '--parameter', 'projectName=Benchmark') + $lifecycle
            $common = @{ Scenario = 'local-catalog'; Provider = 'local'; Tier = $tier; Setup = $setup; Catalog = $Fixtures.Paths.LocalCatalog[$tier] }
            $definitions.Add((New-Definition @common -Operation discover -Arguments $discover))
            $definitions.Add((New-Definition @common -Operation search -Arguments $search))
            $definitions.Add((New-Definition @common -Operation install-dry-run -Arguments ($install + '--dry-run')))
            $definitions.Add((New-Definition @common -Operation install -Arguments $install -ResetWorkspace))
            $definitions.Add((New-Definition @common -Operation audit -Prerequisites @(, $install) -Arguments $audit))
            $definitions.Add((New-Definition @common -Operation update-dry-run -Prerequisites @(, $install) `
                        -Arguments (@('update', '--dry-run') + $lifecycle)))
        }
    }

    if ($Scenarios -contains 'composite') {
        $setup = (Get-BaseSetup) + @(, @('sources', 'add', 'local', 'bench-composite', 'catalog'))
        $install = @('install', 'bench-composite-root') + $lifecycle
        $common = @{ Scenario = 'composite'; Provider = 'local'; Setup = $setup; Catalog = $Fixtures.Paths.Composite }
        $definitions.Add((New-Definition @common -Operation discover -Arguments $discover))
        $definitions.Add((New-Definition @common -Operation install-dry-run -Arguments ($install + '--dry-run')))
        $definitions.Add((New-Definition @common -Operation install -Arguments $install -ResetWorkspace))
        $definitions.Add((New-Definition @common -Operation audit -Prerequisites @(, $install) -Arguments $audit))
    }

    if ($Scenarios -contains 'git-catalog') {
        $setup = (Get-BaseSetup) + @(, @(
                'sources', 'add', 'git', 'bench-git', $Fixtures.Paths.GitCatalog, '--ref', 'main', '--path', 'packs'
            ))
        $common = @{ Scenario = 'git-catalog'; Provider = 'git'; Setup = $setup }
        $definitions.Add((New-Definition @common -Operation discover -Arguments $discover))
        $definitions.Add((New-Definition @common -Operation search -Arguments $search))
        foreach ($tier in $Tiers) {
            $install = @('install', "bench-targets-$tier", '--parameter', 'projectName=Benchmark') + $lifecycle
            $definitions.Add((New-Definition @common -Tier $tier -Operation install-dry-run -Arguments ($install + '--dry-run')))
            $definitions.Add((New-Definition @common -Tier $tier -Operation install -Arguments $install -ResetWorkspace))
        }
    }

    if ($Scenarios -contains 'git-external') {
        foreach ($tier in $Tiers) {
            $setup = (Get-BaseSetup) + @(, @('sources', 'add', 'local', 'bench-external', 'catalog'))
            $install = @('install', "bench-external-$tier", '--accept-sources') + $lifecycle
            $common = @{ Scenario = 'git-external'; Provider = 'git'; Tier = $tier; Setup = $setup; Catalog = $Fixtures.Paths.ExternalCatalog[$tier] }
            $definitions.Add((New-Definition @common -Operation install-dry-run -Arguments ($install + '--dry-run')))
            $definitions.Add((New-Definition @common -Operation install -Arguments $install -ResetWorkspace))
            $definitions.Add((New-Definition @common -Operation audit -Prerequisites @(, $install) -Arguments $audit))
        }
    }

    if ($Scenarios -contains 'oci-tags') {
        $setup = (Get-BaseSetup) + @(, @('sources', 'add', 'oci', 'bench-oci', $script:registry.RegistryUrl, '--path', 'bench'))
        $install = @('install', 'bench-tags') + $lifecycle
        $installOldest = @('install', 'bench-tags@1.0.0') + $lifecycle
        $common = @{ Scenario = 'oci-tags'; Provider = 'oci'; Setup = $setup }
        $definitions.Add((New-Definition @common -Operation discover -Arguments $discover))
        $definitions.Add((New-Definition @common -Operation search -Arguments $search))
        $definitions.Add((New-Definition @common -Operation install-dry-run -Arguments ($install + '--dry-run')))
        $definitions.Add((New-Definition @common -Operation install -Arguments $install -ResetWorkspace))
        $definitions.Add((New-Definition @common -Operation audit -Prerequisites @(, $installOldest) -Arguments $audit))
        $definitions.Add((New-Definition @common -Operation outdated -Prerequisites @(, $installOldest) `
                    -Arguments @('outdated', '--format', 'json')))
        $definitions.Add((New-Definition @common -Operation update-dry-run -Prerequisites @(, $installOldest) `
                    -Arguments (@('update', '--dry-run') + $lifecycle)))
    }
    return $definitions
}

function Publish-OciFixture {
    param(
        [Parameter(Mandatory)]
        $Fixtures
    )

    $environment = New-BenchEnvironment
    try {
        $null = Invoke-LunaSetup -Environment $environment -Arguments @('init')
        $null = Invoke-LunaSetup -Environment $environment -Arguments @(
            'sources', 'add', 'oci', 'bench-oci', $script:registry.RegistryUrl, '--path', 'bench'
        )
        # luna publish only accepts a path below the project directory.
        Copy-Item -LiteralPath $Fixtures.Paths.OciPublish -Destination (Join-Path $environment.Workspace 'publish') -Recurse
        foreach ($version in Get-OciVersions -Count $OciTags) {
            $null = Invoke-LunaSetup -Environment $environment -Arguments @(
                'publish', "publish/$version", '--target', 'bench-oci'
            )
        }
    }
    finally {
        Remove-Directory -Path $environment.Root
    }
}

function Get-FirstLine {
    param([string]$Text)
    return (($Text -split "`r?`n") | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1)
}

function Get-EnvironmentValue {
    param([string]$Name)
    $value = [System.Environment]::GetEnvironmentVariable($Name)
    if ([string]::IsNullOrWhiteSpace($value)) {
        return $null
    }
    return $value
}

function Get-EnvironmentDescription {
    param(
        [Parameter(Mandatory)]
        [string]$LunaVersion
    )

    $zotVersion = $null
    $zotMatch = [regex]::Match(
        [System.IO.File]::ReadAllText($startRegistryScript),
        "(?m)^\`$zotVersion\s*=\s*'(?<value>[^']+)'"
    )
    if ($zotMatch.Success) {
        $zotVersion = $zotMatch.Groups['value'].Value
    }
    $commit = Get-EnvironmentValue 'GITHUB_SHA'
    if ($null -eq $commit) {
        $repositoryCommit = & git -C $PSScriptRoot rev-parse HEAD 2>$null
        if ($LASTEXITCODE -eq 0) {
            $commit = ([string]$repositoryCommit).Trim()
        }
    }
    return [ordered]@{
        lunaVersion       = $LunaVersion
        gitVersion        = (Get-FirstLine ([string](& git --version))) -replace '^git version\s+', ''
        zotVersion        = $zotVersion
        powershellVersion = $PSVersionTable.PSVersion.ToString()
        runtimeIdentifier = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
        osDescription     = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
        osArchitecture    = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
        processorCount    = [System.Environment]::ProcessorCount
        commit            = $commit
        ref               = Get-EnvironmentValue 'GITHUB_REF'
        eventName         = Get-EnvironmentValue 'GITHUB_EVENT_NAME'
        runId             = Get-EnvironmentValue 'GITHUB_RUN_ID'
        runner            = [ordered]@{
            ci           = (Get-EnvironmentValue 'GITHUB_ACTIONS') -eq 'true'
            os           = Get-EnvironmentValue 'RUNNER_OS'
            architecture = Get-EnvironmentValue 'RUNNER_ARCH'
            environment  = Get-EnvironmentValue 'RUNNER_ENVIRONMENT'
            image        = Get-EnvironmentValue 'ImageOS'
            imageVersion = Get-EnvironmentValue 'ImageVersion'
        }
    }
}

$failure = $null
$fixtureIdentity = $null
$lunaVersion = $null
$ociMetric = [ordered]@{ available = $false; method = $null; reason = 'the oci-tags scenario was not selected' }
$environmentDescription = $null
$noFixtures = [ordered]@{ digest = Get-TextDigest -Text ''; components = [ordered]@{}; gitCommits = [ordered]@{} }
$lastResultWrite = [System.Diagnostics.Stopwatch]::new()

# The result document as it stands. Operations not reached yet read as skipped.
function Get-BenchmarkResult {
    param([switch]$Finished)

    if ($null -eq $script:environmentDescription) {
        $script:environmentDescription = Get-EnvironmentDescription -LunaVersion $(if ($lunaVersion) { $lunaVersion } else { 'unknown' })
    }
    $failureRecords = @($operations | Where-Object { $null -ne $_.Failure } | ForEach-Object { $_.Failure })
    if ($null -ne $failure) {
        $failureRecords += @([ordered]@{
                measurement = $null
                state       = 'harness'
                exitCode    = $null
                timedOut    = $false
                message     = $failure.Exception.Message
                counters    = $null
            })
    }
    $result = [ordered]@{
        schemaVersion = $schemaVersion
        kind          = 'lunapack-cli-benchmark'
        generatedAt   = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', $invariantCulture)
        finished      = [bool]$Finished
        environment   = $script:environmentDescription
        configuration = [ordered]@{
            tiers                 = [int[]]$Tiers
            warmSamples           = $Samples

            ociTags               = $OciTags
            scenarios             = [string[]]$Scenarios
            timeBudgetSeconds     = $TimeBudgetSeconds
            commandTimeoutSeconds = $CommandTimeoutSeconds
        }
        fixtures      = if ($null -ne $fixtureIdentity) { $fixtureIdentity } else { $noFixtures }
        metrics       = [ordered]@{
            wallTime     = [ordered]@{
                available = $true
                unit      = 'seconds'
                method    = if ($null -ne $timeCommand) {
                    'Stopwatch around the process, started through /usr/bin/time'
                }
                else {
                    'Stopwatch around the process'
                }
                reason    = $null
            }
            peakMemory   = $memoryMetric
            gitProcesses = [ordered]@{
                available = $true
                method    = 'GIT_TRACE2_EVENT directory; one event file per Git process'
                reason    = $null
            }
            ociRequests  = $ociMetric
        }
        totalSeconds  = $totalTime.Elapsed.TotalSeconds
        measurements  = @($operations | ForEach-Object { ConvertTo-Measurement -Operation $_ })
        failures      = $failureRecords
    }
    return $result
}

# Rewritten while the run progresses, so a run that is stopped from outside
# leaves the measurements it had.
function Write-BenchmarkResult {
    param(
        # Skips the write when the last one is less than ten seconds old.
        [switch]$Throttle,
        # The finished document; without it the current state is written.
        $Result
    )

    if (-not $ResultPath) {
        return
    }
    if ($Throttle -and $lastResultWrite.IsRunning -and $lastResultWrite.Elapsed.TotalSeconds -lt 10) {
        return
    }
    if ($null -eq $Result) {
        $Result = Get-BenchmarkResult
    }
    $resultFile = [System.IO.Path]::GetFullPath($ResultPath)
    $null = [System.IO.Directory]::CreateDirectory((Split-Path -Parent $resultFile))
    # Replaced in one step, so a reader never sees half a document.
    $temporaryFile = "$resultFile.tmp"
    $json = (ConvertTo-Json -InputObject $Result -Depth 12) + "`n"
    # A scanner or indexer can hold the file for a moment on Windows. A write
    # during the run is repeated by the next one; only the last one must land.
    $attempts = if ($Result.finished) { 5 } else { 1 }
    for ($attempt = 1; ; $attempt++) {
        try {
            [System.IO.File]::WriteAllText($temporaryFile, $json, $utf8)
            [System.IO.File]::Move($temporaryFile, $resultFile, $true)
            break
        }
        catch [System.IO.IOException], [System.UnauthorizedAccessException] {
            if ($attempt -ge $attempts) {
                if ($Result.finished) {
                    throw "Unable to write the benchmark result to ${resultFile}: $($_.Exception.Message)"
                }
                Write-Warning "Skipped one write of the benchmark result: $(ConvertTo-LogText -Text $_.Exception.Message)"
                return
            }
            [System.Threading.Thread]::Sleep(200 * $attempt)
        }
    }
    $lastResultWrite.Restart()
}

function Write-Phase {
    param([string]$Message)
    Write-Information ([string]::Format($invariantCulture, '{0} after {1:F0}s.', $Message, $totalTime.Elapsed.TotalSeconds)) -InformationAction Continue
}

try {
    if (Test-Path -LiteralPath $fixtureRoot) {
        throw "Benchmark workspace already holds fixtures: $workspacePath. Use a new directory."
    }
    $null = [System.IO.Directory]::CreateDirectory($workspacePath)
    Write-IsolatedGitConfiguration -Path $gitConfigurationPath
    Write-LoopbackSshScript -Path $loopbackSshPath -FixtureRoot $fixtureRoot
    foreach ($name in $processEnvironment.Keys) {
        [System.Environment]::SetEnvironmentVariable($name, $processEnvironment[$name])
    }

    $versionEnvironment = New-BenchEnvironment
    try {
        $version = Invoke-LunaSetup -Environment $versionEnvironment -Arguments @('--version')
    }
    finally {
        Remove-Directory -Path $versionEnvironment.Root
    }
    $lunaVersion = Get-FirstLine $version.Output
    # From here on a result file exists, whatever stops the run.
    Write-BenchmarkResult

    Write-Information 'Generating fixtures.' -InformationAction Continue
    $fixtures = New-BenchmarkFixtures -Root $fixtureRoot -FixtureTiers $Tiers -TagCount $OciTags
    $fixtureIdentity = $fixtures.Identity

    if ($Scenarios -contains 'oci-tags') {
        Write-Information "Starting the local OCI registry and publishing $OciTags tags." -InformationAction Continue
        # The script waits twice for the registry to answer. With little of the
        # budget left it gives up sooner, within the range the script accepts.
        $readinessTimeout = Get-RegistryReadinessTimeoutSeconds -RemainingSeconds (Get-RemainingSeconds)
        $registryState = & $startRegistryScript -FixtureDirectory (Join-Path $workspacePath 'oci-registry') `
            -ReadinessTimeoutSeconds $readinessTimeout
        $registryUri = [uri]$registryState.RegistryUrl
        if ($registryUri.Scheme -ne 'https' -or $registryUri.Host -ne '127.0.0.1') {
            throw "Local OCI registry must use generated HTTPS on IPv4 loopback: $($registryState.RegistryUrl)"
        }
        $registry = [pscustomobject]@{
            RegistryUrl       = $registryState.RegistryUrl
            CaCertificatePath = $registryState.CaCertificatePath
            StateDirectory    = $registryState.StateDirectory
            LogPath           = Join-Path $registryState.StateDirectory 'registry-stdout.log'
        }
        $registryClient = [System.Net.Http.HttpClient]::new(
            (New-FixtureTlsHandler -CaCertificatePath $registry.CaCertificatePath)
        )
        $registryClient.Timeout = [TimeSpan]::FromSeconds(10)
        # Minutes can pass between two markers; a kept connection would be stale.
        $registryClient.DefaultRequestHeaders.ConnectionClose = $true
        Publish-OciFixture -Fixtures $fixtures
        $ociMetric = [ordered]@{
            available = $true
            method    = 'HTTP API lines of the local Zot registry log, split per OCI command by marker requests'
            reason    = $null
        }
    }

    Write-Phase 'Fixtures ready'
    # Smaller tiers run first, so a time budget cuts off the most expensive
    # ones. Within a tier the operations that reach a provider come first:
    # their counters are what the comparison is for.
    foreach ($definition in (Get-Definitions -Fixtures $fixtures | Sort-Object -Stable -Property @(
                { if ($null -eq $_.Tier) { 0 } else { $_.Tier } }
                { if ($_.Provider -in 'git', 'oci') { 0 } else { 1 } }
            ))) {
        $operations.Add((New-Operation -Definition $definition))
    }
    Write-BenchmarkResult

    # Counters need one sample and timings several. Every operation therefore
    # gets its cold sample before the remaining time goes to warm samples.
    foreach ($operation in $operations) {
        if ((Get-RemainingSeconds) -le 0) {
            break
        }
        Write-Information "[$($operation.Definition.Id)] cold: luna $($operation.Definition.Arguments -join ' ')" -InformationAction Continue
        $operation.Status = 'measuring'
        Invoke-Sample -Operation $operation -State cold
        Write-BenchmarkResult -Throttle
    }
    Write-BenchmarkResult
    Write-Phase 'Cold samples taken'

    # Warm samples are taken one per operation in turn, most valuable first. A
    # timing is only judged from three samples on, and the largest tier costs
    # more than all others together. So the smaller tiers get their three
    # samples first, then the largest tier, then everything gets the rest.
    $largestTier = ($Tiers | Measure-Object -Maximum).Maximum
    $isLargest = { param($operation) $Tiers.Count -gt 1 -and $operation.Definition.Tier -eq $largestTier }
    $judgedSamples = [math]::Min(3, $Samples)
    $rounds = @(
        @{ Name = 'smaller tiers'; From = 1; To = $judgedSamples; Largest = $false }
        @{ Name = 'largest tier'; From = 1; To = $judgedSamples; Largest = $true }
        @{ Name = 'all tiers'; From = $judgedSamples + 1; To = $Samples; Largest = $null }
    )
    foreach ($round in $rounds) {
        $selected = @($operations | Where-Object {
                $null -eq $round.Largest -or (& $isLargest $_) -eq $round.Largest
            })
        for ($pass = $round.From; $pass -le $round.To -and $selected.Count -gt 0 -and (Get-RemainingSeconds) -gt 0; $pass++) {
            Write-Information "Warm sample $pass of $Samples, $($round.Name)." -InformationAction Continue
            foreach ($operation in $selected) {
                if ($operation.Status -ne 'measuring') {
                    continue
                }
                if ((Get-RemainingSeconds) -le 0) {
                    break
                }
                Invoke-Sample -Operation $operation -State warm
                Write-BenchmarkResult -Throttle
            }
        }
        Write-Phase "Warm samples for $($round.Name) taken"
    }
}
catch {
    $failure = $_
}
finally {
    if ($null -ne $registryClient) {
        $registryClient.Dispose()
    }
    if ($null -ne $registry) {
        try {
            & $stopRegistryScript -StateDirectory $registry.StateDirectory
        }
        catch {
            Write-Warning "OCI registry cleanup failed: $(ConvertTo-LogText -Text $_.Exception.Message)"
        }
    }
    Restore-ProcessEnvironment
}
$totalTime.Stop()

$finalResult = Get-BenchmarkResult -Finished
$measured = $finalResult.measurements
if ($ResultPath) {
    try {
        Write-BenchmarkResult -Result $finalResult
        Write-Information "Benchmark results written to $([System.IO.Path]::GetFullPath($ResultPath))." -InformationAction Continue
    }
    catch {
        # Reported after the cleanup below, unless an earlier error already is.
        Write-Warning (ConvertTo-LogText -Text $_.Exception.Message)
        if ($null -eq $failure) {
            $failure = $_
        }
    }
}

if (-not $KeepWorkspace) {
    foreach ($operation in $operations) {
        if ($null -ne $operation.Environment) {
            Remove-Directory -Path $operation.Environment.Root
        }
    }
}
if ($removeWorkspace) {
    Remove-Directory -Path $workspacePath
}

Write-Information ([string]::Format(
        $invariantCulture,
        '{0} operations in {1:F1}s: {2} completed, {3} with fewer warm samples, {4} failed, {5} timed out, {6} skipped; {7} stopped by the time budget while running.',
        $measured.Count,
        $totalTime.Elapsed.TotalSeconds,
        @($measured | Where-Object { $_.status -eq 'completed' }).Count,
        @($measured | Where-Object { $_.status -eq 'partial' }).Count,
        @($measured | Where-Object { $_.status -eq 'failed' }).Count,
        @($measured | Where-Object { $_.status -eq 'timed-out' }).Count,
        @($measured | Where-Object { $_.status -eq 'skipped' }).Count,
        @($measured | Where-Object { $null -ne $_.budgetStop }).Count
    )) -InformationAction Continue

if ($null -ne $failure) {
    # One line, as for a failed operation. The result file has the whole text.
    throw "The benchmark harness failed: $(Get-LogSummary -Message $failure.Exception.Message)"
}

#endregion
