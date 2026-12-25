#requires -Version 7.0

<#
.SYNOPSIS
  Fails when the format task would change a file.

.DESCRIPTION
  Runs ./format.ps1 and then asks Git which files are different. The format
  steps have no mode that only checks, so this script lets them format and
  looks at the result. It commits and pushes nothing.

  The script needs a working folder without uncommitted changes. Otherwise it
  could not tell a file that the format task changed from a file that was
  already changed.

  The script ends with exit code 0 when the format task changed no file,
  with 1 when it changed at least one, and with 2 when the check could not
  run.

.PARAMETER Scope
  The files to format. "all" is every file and is the default. "changed" is
  the files that differ from the merge base of HEAD and the base ref.

.PARAMETER Base
  The ref that "changed" compares with. The default is origin/main.

.EXAMPLE
  ./eng/github/format-check.ps1

.EXAMPLE
  ./eng/github/format-check.ps1 -Scope changed -Base origin/main
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [ValidateSet('all', 'changed')]
    [string] $Scope = 'all',

    [string] $Base = 'origin/main'
)

$ErrorActionPreference = 'Stop'

# Exit code for a check that could not run, as opposed to a finding.
$runError = 2

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path

# Returns the files that differ from the last commit, and the new files.
function Get-ChangedFiles {
    # "-z" stops Git from quoting paths, and each entry is "XY path".
    $encoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    try {
        $output = & git -C $root status --porcelain=v1 --untracked-files=all --no-renames -z -- .
    }
    finally {
        [Console]::OutputEncoding = $encoding
    }
    if ($LASTEXITCODE -ne 0) {
        throw "'git status' failed with exit code $LASTEXITCODE."
    }
    return @(($output -join "`n") -split "`0" | Where-Object { $_.Length -gt 3 } | ForEach-Object { $_.Substring(3) })
}

try {
    if (-not (Get-Command -Name git -CommandType Application -ErrorAction SilentlyContinue)) {
        throw "the check needs Git, and the 'git' command was not found."
    }
    $inside = & git -C $root rev-parse --is-inside-work-tree 2> $null
    if ($LASTEXITCODE -ne 0 -or $inside -ne 'true') {
        throw "the check needs a Git repository, and '$root' is not inside one."
    }
    $task = Join-Path $root 'format.ps1'
    if (-not (Test-Path -LiteralPath $task -PathType Leaf)) {
        throw "the format task '$task' does not exist."
    }
    $before = @(Get-ChangedFiles)
    if ($before.Count -gt 0) {
        throw "the working folder has uncommitted changes, for example '$($before[0])'. Commit or stash them, and run the check again."
    }
}
catch {
    Write-Host "format-check: $($_.Exception.Message)"
    exit $runError
}

& pwsh -NoLogo -NoProfile -File $task -Scope $Scope -Base $Base | Out-Host
if ($LASTEXITCODE -ne 0) {
    Write-Host "format-check: the format task ended with exit code $LASTEXITCODE, so the check could not run. Its message is above."
    exit $runError
}

try {
    $after = @(Get-ChangedFiles)
}
catch {
    Write-Host "format-check: $($_.Exception.Message)"
    exit $runError
}
if ($after.Count -eq 0) {
    Write-Host 'format-check: the format task changed no file.'
    exit 0
}

Write-Host "format-check: the format task changed $($after.Count) file(s):"
foreach ($file in $after) {
    Write-Host "  $file"
}
& git -C $root --no-pager diff --stat -- . | Out-Host
Write-Host 'format-check: run ./format.ps1 on your computer and commit the result.'
exit 1
