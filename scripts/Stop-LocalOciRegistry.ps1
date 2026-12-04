#Requires -PSEdition Core

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$StateDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$stateRoot = [System.IO.Path]::GetFullPath($StateDirectory)
if (-not (Test-Path -LiteralPath $stateRoot)) {
    return
}

$statePath = Join-Path $stateRoot 'fixture-state.json'
if (-not (Test-Path -LiteralPath $statePath -PathType Leaf)) {
    throw "OCI registry fixture state is missing: $statePath"
}

$state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
if ($state.FixtureMarker -ne 'lunapack-local-oci-registry-v1') {
    throw "OCI registry fixture state marker is invalid: $statePath"
}
$fixturePath = [System.IO.Path]::GetFullPath([string]$state.FixtureDirectory)
if (-not [string]::Equals(
    $fixturePath,
    $stateRoot,
    [System.StringComparison]::OrdinalIgnoreCase
)) {
    throw 'OCI registry fixture state points outside the requested state directory.'
}
$binaryPath = [System.IO.Path]::GetFullPath([string]$state.RegistryBinaryPath)
$fixturePrefix = $fixturePath.TrimEnd(
    [System.IO.Path]::DirectorySeparatorChar,
    [System.IO.Path]::AltDirectorySeparatorChar
) + [System.IO.Path]::DirectorySeparatorChar
if (-not $binaryPath.StartsWith($fixturePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'OCI registry fixture binary path is outside the fixture directory.'
}

$registryProcess = Get-Process -Id ([int]$state.ProcessId) -ErrorAction SilentlyContinue
if ($null -ne $registryProcess) {
    try {
        $startTicks = $registryProcess.StartTime.ToUniversalTime().Ticks
        if ($startTicks -eq [long]$state.ProcessStartTimeUtcTicks) {
            $registryProcess.Kill($true)
            if (-not $registryProcess.WaitForExit(10000)) {
                throw "Local OCI registry process $($state.ProcessId) did not stop."
            }
        }
        else {
            Write-Warning "OCI registry process ID $($state.ProcessId) was reused; it was not stopped."
        }
    }
    finally {
        $registryProcess.Dispose()
    }
}

$cleanupError = $null
for ($attempt = 0; $attempt -lt 5; $attempt++) {
    try {
        Remove-Item -LiteralPath $fixturePath -Recurse -Force -ErrorAction Stop
        $cleanupError = $null
        break
    }
    catch {
        $cleanupError = $_
        [System.Threading.Thread]::Sleep(250)
    }
}
if ($null -ne $cleanupError) {
    throw "Unable to remove OCI registry fixture '$fixturePath': $($cleanupError.Exception.Message)"
}
