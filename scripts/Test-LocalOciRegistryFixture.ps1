#Requires -PSEdition Core

[CmdletBinding()]
param(
    [string]$FixtureDirectory = (Join-Path ([System.IO.Path]::GetTempPath()) "luna-oci-registry-check-$([guid]::NewGuid().ToString('N'))"),
    [ValidateRange(5, 300)]
    [int]$ReadinessTimeoutSeconds = 60
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$startScript = Join-Path $PSScriptRoot 'Start-LocalOciRegistry.ps1'
$stopScript = Join-Path $PSScriptRoot 'Stop-LocalOciRegistry.ps1'
$fixture = $null
try {
    $fixture = & $startScript `
        -FixtureDirectory $FixtureDirectory `
        -ReadinessTimeoutSeconds $ReadinessTimeoutSeconds
    if (-not $fixture.RegistryUrl.StartsWith('https://localhost:')) {
        throw "Unexpected registry URL: $($fixture.RegistryUrl)"
    }
    if (-not (Test-Path -LiteralPath $fixture.CaCertificatePath -PathType Leaf)) {
        throw 'Registry fixture CA certificate is missing.'
    }
    if ($null -eq (Get-Process -Id $fixture.ProcessId -ErrorAction SilentlyContinue)) {
        throw "Registry process $($fixture.ProcessId) is not running after readiness."
    }
    Write-Information "Local HTTPS OCI registry fixture is ready at $($fixture.RegistryUrl)." -InformationAction Continue
}
finally {
    if ($null -ne $fixture) {
        & $stopScript -StateDirectory $fixture.StateDirectory
        if (Test-Path -LiteralPath $FixtureDirectory) {
            throw "OCI registry fixture directory was not removed: $FixtureDirectory"
        }
        if ($null -ne (Get-Process -Id $fixture.ProcessId -ErrorAction SilentlyContinue)) {
            throw "OCI registry process $($fixture.ProcessId) is still running."
        }
        Write-Information 'Local HTTPS OCI registry fixture stopped and removed.' -InformationAction Continue
    }
    elseif (Test-Path -LiteralPath $FixtureDirectory) {
        & $stopScript -StateDirectory $FixtureDirectory
    }
}
