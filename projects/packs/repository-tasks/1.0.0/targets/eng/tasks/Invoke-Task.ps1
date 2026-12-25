#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
  Runs the step scripts of one repository task.

.DESCRIPTION
  The root scripts (init.ps1, format.ps1, lint.ps1, test.ps1, start.ps1 and
  clean.ps1) call this script. It runs every "*.ps1" file in the folder
  "<task>.d" next to this script, in file name order, and stops at the first
  step that fails. A task without steps succeeds.

  See README.md in this folder for how to add a step.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('init', 'format', 'lint', 'test', 'start', 'clean')]
    [string] $Task,

    [Parameter(Mandatory)]
    [string] $RepositoryRoot,

    [ValidateSet('all', 'staged', 'changed')]
    [string] $Scope = 'all',

    [string] $Base = 'origin/main',

    [string[]] $Arguments = @()
)

$ErrorActionPreference = 'Stop'

# Exit code for a Git query that failed, as opposed to a step that failed.
$queryError = 2

# Returns the paths that a Git command prints with "-z".
function Get-GitPaths {
    param([string[]] $GitArguments)

    # Git prints paths as UTF-8, and "-z" stops it from quoting them.
    $encoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    try {
        $output = & git -C $RepositoryRoot @GitArguments
    }
    finally {
        [Console]::OutputEncoding = $encoding
    }
    if ($LASTEXITCODE -ne 0) {
        throw "'git $($GitArguments -join ' ')' failed with exit code $LASTEXITCODE."
    }
    return @(($output -join "`n") -split "`0" | Where-Object { $_ -ne '' })
}

function Get-ScopedFiles {
    if ($Scope -eq 'staged') {
        return Get-GitPaths @('diff', '--cached', '--name-only', '--diff-filter=ACMR', '-z')
    }

    & git -C $RepositoryRoot rev-parse --verify --quiet "$Base^{commit}" *> $null
    if ($LASTEXITCODE -ne 0) {
        throw "the base ref '$Base' does not exist. Fetch it, or name another ref with -Base."
    }
    $mergeBase = & git -C $RepositoryRoot merge-base HEAD $Base
    if ($LASTEXITCODE -ne 0 -or -not $mergeBase) {
        throw "HEAD and the base ref '$Base' have no common commit."
    }
    # Committed, staged and unstaged changes since the merge base, and new files.
    $changed = Get-GitPaths @('diff', '--name-only', '--diff-filter=ACMR', '-z', "$mergeBase")
    $untracked = Get-GitPaths @('ls-files', '--others', '--exclude-standard', '-z')
    return @(@($changed) + @($untracked) | Sort-Object -Unique)
}

$RepositoryRoot = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$stepFolder = Join-Path $PSScriptRoot "$Task.d"
$steps = @()
if (Test-Path -LiteralPath $stepFolder -PathType Container) {
    $steps = @(
        Get-ChildItem -LiteralPath $stepFolder -Filter '*.ps1' -File |
            Sort-Object -Property Name
    )
}

if ($steps.Count -eq 0) {
    Write-Host "${Task}: nothing to do. There are no step scripts in eng/tasks/$Task.d."
    exit 0
}

$files = $null
if ($Scope -ne 'all') {
    try {
        $files = @(
            Get-ScopedFiles |
                Where-Object { Test-Path -LiteralPath (Join-Path $RepositoryRoot $_) -PathType Leaf }
        )
    }
    catch {
        Write-Host "${Task}: $($_.Exception.Message)"
        exit $queryError
    }
    if ($files.Count -eq 0) {
        Write-Host "${Task}: nothing to do. There are no $Scope files."
        exit 0
    }
}

$context = [pscustomobject]@{
    Task           = $Task
    Scope          = $Scope
    Files          = $files
    RepositoryRoot = $RepositoryRoot
    Arguments      = $Arguments
}

Push-Location -LiteralPath $RepositoryRoot
try {
    foreach ($step in $steps) {
        Write-Host "${Task}: $($step.Name)"
        $global:LASTEXITCODE = 0
        try {
            & $step.FullName $context
        }
        catch {
            Write-Host "${Task}: $($step.Name) failed: $($_.Exception.Message)"
            exit 1
        }
        if ($LASTEXITCODE -ne 0) {
            Write-Host "${Task}: $($step.Name) failed with exit code $LASTEXITCODE."
            exit $LASTEXITCODE
        }
        Set-Location -LiteralPath $RepositoryRoot
    }
}
finally {
    Pop-Location
}

Write-Host "${Task}: $($steps.Count) step(s) succeeded."
exit 0
