#Requires -PSEdition Core

<#
.SYNOPSIS
Runs the complete Luna CLI pack lifecycle and reports per-command timings.

.DESCRIPTION
Each command is assigned a budget tier. Cached commands must not need network
work beyond resolving the source ref, because the Git source catalog cache is
reused when the resolved commit is unchanged. Network commands fetch pack
content or populate the catalog cache. A budget of 0 disables enforcement for
that tier.
#>
[CmdletBinding()]
param(
    [string]$LunaPath = 'luna',
    [string]$SourceRef = 'main',
    [string]$Workspace = (Join-Path ([System.IO.Path]::GetTempPath()) "luna-sanity-$([guid]::NewGuid().ToString('N'))"),
    [ValidateRange(0, 3600)]
    [double]$CachedOperationBudgetSeconds = 0,
    [ValidateRange(0, 3600)]
    [double]$NetworkOperationBudgetSeconds = 0,
    [string]$TimingReportPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$lunaCommand = Get-Command $LunaPath -CommandType Application -ErrorAction Stop | Select-Object -First 1
$lunaExecutable = $lunaCommand.Source
$workspacePath = [System.IO.Path]::GetFullPath($Workspace)
$removeWorkspace = -not $PSBoundParameters.ContainsKey('Workspace')
$timings = [System.Collections.Generic.List[pscustomobject]]::new()
$budgets = @{
    Cached  = $CachedOperationBudgetSeconds
    Network = $NetworkOperationBudgetSeconds
}

function Invoke-Luna {
    param(
        [Parameter(Mandatory)]
        [string[]]$Arguments,

        [ValidateSet('Cached', 'Network', 'Untimed')]
        [string]$Tier = 'Cached'
    )

    Write-Information "luna $($Arguments -join ' ')" -InformationAction Continue
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $lunaExecutable
    $startInfo.WorkingDirectory = $workspacePath
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardInput = $true
    foreach ($argument in $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        if (-not $process.Start()) {
            throw "Unable to start Luna CLI."
        }

        $process.StandardInput.Close()
        $process.WaitForExit()
        $stopwatch.Stop()
        if ($process.ExitCode -ne 0) {
            throw "luna $($Arguments -join ' ') failed with exit code $($process.ExitCode)."
        }
    }
    finally {
        $process.Dispose()
    }

    if ($Tier -eq 'Untimed') {
        return
    }

    $timings.Add([pscustomobject]@{
            Command = "luna $($Arguments[0..([Math]::Min(1, $Arguments.Count - 1))] -join ' ')"
            Tier    = $Tier
            Seconds = [Math]::Round($stopwatch.Elapsed.TotalSeconds, 2)
        })
    Write-Information ("  completed in {0:N2}s ({1})" -f $stopwatch.Elapsed.TotalSeconds, $Tier) -InformationAction Continue
}

function Format-Seconds([double]$Value) {
    $Value.ToString('N2', [cultureinfo]::InvariantCulture)
}

function Write-TimingReport {
    if ($timings.Count -eq 0) {
        return
    }

    $total = ($timings | Measure-Object -Property Seconds -Sum).Sum
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("### Luna CLI timings ($([System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier))")
    $lines.Add('')
    $lines.Add('| Command | Tier | Seconds | Budget |')
    $lines.Add('| --- | --- | ---: | ---: |')
    foreach ($timing in $timings) {
        $budget = $budgets[$timing.Tier]
        $budgetText = if ($budget -gt 0) { Format-Seconds $budget } else { '-' }
        $marker = if ($budget -gt 0 -and $timing.Seconds -gt $budget) { ' :x:' } else { '' }
        $lines.Add("| ``$($timing.Command)`` | $($timing.Tier) | $(Format-Seconds $timing.Seconds)$marker | $budgetText |")
    }
    $lines.Add("| **Total** | | **$(Format-Seconds $total)** | |")
    $lines | ForEach-Object { Write-Information $_ -InformationAction Continue }
    if ($TimingReportPath) {
        Add-Content -LiteralPath $TimingReportPath -Value (($lines -join [Environment]::NewLine) + [Environment]::NewLine)
    }
}

function Assert-OperationBudget {
    $slow = @(
        $timings | Where-Object {
            $budget = $budgets[$_.Tier]
            $budget -gt 0 -and $_.Seconds -gt $budget
        }
    )
    if ($slow.Count -gt 0) {
        $details = ($slow | ForEach-Object { "$($_.Command) took $($_.Seconds)s (budget $($budgets[$_.Tier])s)" }) -join '; '
        throw "Luna CLI operations exceeded their performance budget: $details."
    }
}

try {
    New-Item -ItemType Directory -Force -Path $workspacePath | Out-Null

    # The first launch of a freshly published executable can include OS-level
    # scanning and page-in costs that are unrelated to Luna itself.
    Invoke-Luna -Arguments @('--version') -Tier Untimed
    Invoke-Luna -Arguments @('init')
    Invoke-Luna -Arguments @('sources', 'add', 'github', 'lunapack', 'lunarisdigitalsolutions/lunapack', '--ref', $SourceRef, '--path', 'projects/packs')
    Invoke-Luna -Arguments @('sources', 'list')
    # The first catalog read populates the Git source catalog cache.
    Invoke-Luna -Arguments @('discover') -Tier Network
    Invoke-Luna -Arguments @('search', 'luna')
    Invoke-Luna -Arguments @('validate', 'lunapack-testing@1.0.0')
    Invoke-Luna -Arguments @('inspect', 'lunapack-testing@1.0.0')
    Invoke-Luna -Tier Network -Arguments @(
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
    )
    Invoke-Luna -Arguments @('audit')
    Invoke-Luna -Arguments @('outdated')
    Invoke-Luna -Arguments @('update', 'lunapack-testing', '--scripts', 'skip') -Tier Network
    Invoke-Luna -Arguments @('audit')
    Invoke-Luna -Arguments @('uninstall', 'lunapack-testing', '--scripts', 'skip') -Tier Network
    Invoke-Luna -Arguments @('audit')
    Write-TimingReport
    Assert-OperationBudget
}
finally {
    if ($removeWorkspace -and (Test-Path -LiteralPath $workspacePath)) {
        Remove-Item -LiteralPath $workspacePath -Recurse -Force
    }
}
