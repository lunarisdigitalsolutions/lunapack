#requires -Version 7.0

<#
.SYNOPSIS
  Runs the automated tests.

.DESCRIPTION
  Runs the step scripts in eng/tasks/test.d in file name order. Arguments
  that this script does not know are passed on to the steps.

.EXAMPLE
  ./test.ps1
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(ValueFromRemainingArguments)]
    [string[]] $Arguments = @()
)

& (Join-Path $PSScriptRoot 'eng/tasks/Invoke-Task.ps1') `
    -Task test `
    -RepositoryRoot $PSScriptRoot `
    -Arguments $Arguments
exit $LASTEXITCODE
