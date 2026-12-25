#requires -Version 7.0

<#
.SYNOPSIS
  Prepares a fresh clone for work: restores dependencies and tools.

.DESCRIPTION
  Runs the step scripts in eng/tasks/init.d in file name order. Arguments
  that this script does not know are passed on to the steps.

.EXAMPLE
  ./init.ps1
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(ValueFromRemainingArguments)]
    [string[]] $Arguments = @()
)

& (Join-Path $PSScriptRoot 'eng/tasks/Invoke-Task.ps1') `
    -Task init `
    -RepositoryRoot $PSScriptRoot `
    -Arguments $Arguments
exit $LASTEXITCODE
