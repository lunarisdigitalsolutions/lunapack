#requires -Version 7.0

<#
.SYNOPSIS
  Formats files in place.

.DESCRIPTION
  Runs the step scripts in eng/tasks/format.d in file name order. Arguments
  that this script does not know are passed on to the steps.

.PARAMETER Scope
  The files to work on. "all" is every file. "staged" is the files staged for
  the next commit. "changed" is the files that differ from the merge base of
  HEAD and the base ref, including uncommitted and new files.

.PARAMETER Base
  The ref that "changed" compares with. The default is origin/main.

.EXAMPLE
  ./format.ps1

.EXAMPLE
  ./format.ps1 -Scope staged

.EXAMPLE
  ./format.ps1 -Scope changed -Base origin/release
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [ValidateSet('all', 'staged', 'changed')]
    [string] $Scope = 'all',

    [string] $Base = 'origin/main',

    [Parameter(ValueFromRemainingArguments)]
    [string[]] $Arguments = @()
)

& (Join-Path $PSScriptRoot 'eng/tasks/Invoke-Task.ps1') `
    -Task format `
    -RepositoryRoot $PSScriptRoot `
    -Scope $Scope `
    -Base $Base `
    -Arguments $Arguments
exit $LASTEXITCODE
