#requires -Version 7.0

<#
.SYNOPSIS
  Runs the parts of the .NET pipeline that no root task covers.

.DESCRIPTION
  The workflow ".NET CI" calls this script between the root tasks.

  - "restore" checks that every project has a committed lock file, and restores in
    locked mode. NuGet itself accepts a missing lock file and writes a new
    one, so only this check notices it.
  - "build" builds without another restore. A warning is an error.
  - "clear-tests" removes the test results, so that only new ones count.
  - "check-tests" fails when the TRX reports in artifacts/test-results do not
    add up to at least one executed test. Skipped tests do not count.

  "restore" and "build" work on every solution in the repository, or on every
  project when there is no solution.

.EXAMPLE
  ./eng/github/ci-dotnet.ps1 restore
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('restore', 'build', 'clear-tests', 'check-tests')]
    [string] $Step
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '../..')

# Ends the script with one line instead of a stack trace.
function Stop-Step([string] $Message) {
    Write-Host "ci-dotnet: $Message"
    exit 1
}

function Get-TrackedFiles([string[]] $Patterns) {
    $encoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    try {
        $files = @(git -c core.quotepath=off ls-files -- @Patterns)
    }
    finally {
        [Console]::OutputEncoding = $encoding
    }
    if ($LASTEXITCODE -ne 0) { Stop-Step 'Git cannot list the files of the repository.' }
    return $files
}

$results = 'artifacts/test-results'

if ($Step -eq 'clear-tests') {
    if (Test-Path -LiteralPath $results) { Remove-Item -LiteralPath $results -Recurse -Force }
    exit 0
}

if ($Step -eq 'check-tests') {
    $executed = 0
    foreach ($report in Get-ChildItem $results -Filter '*.trx' -File -Recurse -Force -ErrorAction Ignore) {
        $trx = [xml](Get-Content -LiteralPath $report.FullName -Raw)
        $executed += [int] $trx.TestRun.ResultSummary.Counters.executed
    }
    if ($executed -eq 0) {
        Stop-Step "no test ran. The TRX reports in $results count no executed test. Add a test project, for example with the pack foundation-dotnet-testing. A test step of your own must write TRX reports there."
    }
    Write-Host "ci-dotnet: $executed test(s) ran."
    exit 0
}

$projects = @(Get-TrackedFiles '*.csproj', '*.fsproj', '*.vbproj')
if ($projects.Count -eq 0) {
    Stop-Step 'there is no committed .NET project. Commit a project, its packages.lock.json and a test project before you merge this workflow.'
}
$targets = @(Get-TrackedFiles '*.sln', '*.slnx')
if ($targets.Count -eq 0) { $targets = $projects }

if ($Step -eq 'restore') {
    # A lock file that only exists on the runner does not lock anything.
    $committed = @(Get-TrackedFiles '*.lock.json')
    # NuGet also reads packages.<project>.lock.json, for two projects in one folder.
    $unlocked = @($projects | Where-Object {
            $folder = $_ -replace '[^/]+$'
            $name = [System.IO.Path]::GetFileNameWithoutExtension($_).Replace(' ', '_')
            -not @("${folder}packages.lock.json", "${folder}packages.$name.lock.json").Where({
                    $_ -cin $committed -and (Test-Path -LiteralPath $_)
                })
        })
    if ($unlocked.Count -gt 0) {
        Stop-Step "no committed packages.lock.json for: $($unlocked -join ', '). Set RestorePackagesWithLockFile to true, run 'dotnet restore', and commit the lock files."
    }
}

foreach ($target in $targets) {
    if ($Step -eq 'restore') { dotnet restore $target --locked-mode }
    else { dotnet build $target --no-restore -warnaserror }
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
