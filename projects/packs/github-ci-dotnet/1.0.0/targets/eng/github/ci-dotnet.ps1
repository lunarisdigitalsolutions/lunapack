#requires -Version 7.0

<#
.SYNOPSIS
  Runs the parts of the .NET pipeline that no root task covers.

.DESCRIPTION
  The workflow ".NET CI" calls this script between the root tasks.

  - "restore" checks that every project has a lock file, and restores in
    locked mode. NuGet itself accepts a missing lock file and writes a new
    one, so only this check notices it.
  - "build" builds without another restore. A warning is an error.
  - "check-tests" fails when the test task left no test result.

  "restore" and "build" work on every solution in the repository, or on every
  project when there is no solution.

.EXAMPLE
  ./eng/github/ci-dotnet.ps1 restore
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('restore', 'build', 'check-tests')]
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

if ($Step -eq 'check-tests') {
    if (-not (Get-ChildItem 'artifacts/test-results' -File -Recurse -ErrorAction Ignore)) {
        Stop-Step 'no test ran. ./test.ps1 left no file in artifacts/test-results. Add a test project and a test step, for example with the pack foundation-dotnet-testing.'
    }
    exit 0
}

$projects = @(Get-TrackedFiles '*.csproj', '*.fsproj', '*.vbproj')
if ($projects.Count -eq 0) {
    Stop-Step 'there is no committed .NET project. Commit a project, its packages.lock.json and a test project before you merge this workflow.'
}
$targets = @(Get-TrackedFiles '*.sln', '*.slnx')
if ($targets.Count -eq 0) { $targets = $projects }

if ($Step -eq 'restore') {
    # NuGet also reads packages.<project>.lock.json, for two projects in one folder.
    $unlocked = @($projects | Where-Object {
            $folder = Join-Path '.' (Split-Path $_)
            $name = [System.IO.Path]::GetFileNameWithoutExtension($_).Replace(' ', '_')
            -not (Test-Path -LiteralPath (Join-Path $folder 'packages.lock.json')) -and
            -not (Test-Path -LiteralPath (Join-Path $folder "packages.$name.lock.json"))
        })
    if ($unlocked.Count -gt 0) {
        Stop-Step "no packages.lock.json for: $($unlocked -join ', '). Set RestorePackagesWithLockFile to true, run 'dotnet restore', and commit the lock files."
    }
}

foreach ($target in $targets) {
    if ($Step -eq 'restore') { dotnet restore $target --locked-mode }
    else { dotnet build $target --no-restore -warnaserror }
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
