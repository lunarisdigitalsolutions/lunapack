#requires -Version 7.0

<#
.SYNOPSIS
  Removes build output and other generated files.

.DESCRIPTION
  Runs the step scripts in eng/tasks/clean.d in file name order. Arguments
  that this script does not know are passed on to the steps.

.EXAMPLE
  ./clean.ps1
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(ValueFromRemainingArguments)]
    [string[]] $Arguments = @()
)

& (Join-Path $PSScriptRoot 'eng/tasks/Invoke-Task.ps1') `
    -Task clean `
    -RepositoryRoot $PSScriptRoot `
    -Arguments $Arguments
exit $LASTEXITCODE
