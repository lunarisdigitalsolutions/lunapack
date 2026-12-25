#requires -Version 7.0

<#
.SYNOPSIS
  Starts the software locally.

.DESCRIPTION
  Runs the step scripts in eng/tasks/start.d in file name order. Arguments
  that this script does not know are passed on to the steps.

.EXAMPLE
  ./start.ps1
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(ValueFromRemainingArguments)]
    [string[]] $Arguments = @()
)

& (Join-Path $PSScriptRoot 'eng/tasks/Invoke-Task.ps1') `
    -Task start `
    -RepositoryRoot $PSScriptRoot `
    -Arguments $Arguments
exit $LASTEXITCODE
