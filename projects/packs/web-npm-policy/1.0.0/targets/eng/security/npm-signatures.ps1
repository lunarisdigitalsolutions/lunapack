#requires -Version 7.0

<#
.SYNOPSIS
  Checks the registry signatures of the installed npm packages.

.DESCRIPTION
  Runs "npm audit signatures" in the repository root. npm compares the
  signature and the provenance attestation of every installed package with the
  keys of the registry. The check needs the network and the installed packages.

  Exit code 0 means that every signature is valid, or that there is no
  package.json. Exit code 1 means that a signature is missing or not valid.
  Exit code 2 means that the check could not run.

  Known vulnerabilities are the subject of dependency-scan.ps1.

.EXAMPLE
  ./eng/security/npm-signatures.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

# Exit code for a check that could not run, as opposed to a finding.
$scanError = 2

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path

if (-not (Test-Path -LiteralPath (Join-Path $root 'package.json') -PathType Leaf)) {
    Write-Host 'npm-signatures: nothing to check. There is no package.json.'
    exit 0
}
foreach ($needed in @('package-lock.json', 'node_modules')) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $needed))) {
        Write-Host "npm-signatures: there is no $needed. Run 'npm install' first."
        exit $scanError
    }
}
if (-not (Get-Command -Name npm -CommandType Application -ErrorAction SilentlyContinue)) {
    Write-Host "npm-signatures: the 'npm' command was not found."
    exit $scanError
}

Push-Location -LiteralPath $root
try {
    $all = @(& npm audit signatures --json 2>&1)
    $code = $LASTEXITCODE
}
finally {
    Pop-Location
}
$output = @($all | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] }) -join "`n"
$report = $null
try {
    $report = $output | ConvertFrom-Json
}
catch {
    $report = $null
}

# npm also ends with exit code 1 when it could not reach the registry. Only a
# report with both lists counts as an answer.
if ($null -eq $report -or
    -not $report.PSObject.Properties['invalid'] -or
    -not $report.PSObject.Properties['missing']) {
    Write-Host "npm-signatures: 'npm audit signatures' gave no result (exit code $code)."
    $all | Select-Object -First 5 | ForEach-Object { Write-Host "  $_" }
    exit $scanError
}

$findings = 0
foreach ($kind in @('invalid', 'missing')) {
    foreach ($package in @($report.$kind)) {
        Write-Host "  ${kind}: $($package.name)@$($package.version) from $($package.registry)"
        $findings++
    }
}
if ($findings -gt 0) {
    Write-Host "npm-signatures: $findings package(s) without a valid signature."
    exit 1
}
if ($code -ne 0) {
    Write-Host "npm-signatures: 'npm audit signatures' failed with exit code $code."
    exit $scanError
}
Write-Host 'npm-signatures: every installed package has a valid signature.'
exit 0
