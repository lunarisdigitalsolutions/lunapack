#Requires -PSEdition Core

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$StateDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-UnixProcessIdentity {
    param(
        [Parameter(Mandatory)]
        [int]$ProcessId,
        [Parameter(Mandatory)]
        [string]$ProcessIdentity
    )

    $ps = Get-Command 'ps' -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $ps) {
        throw 'The ps command is required to verify the local OCI registry process identity.'
    }

    $processEnvironment = @(& $ps.Source 'eww' '-p' $ProcessId.ToString(
        [System.Globalization.CultureInfo]::InvariantCulture
    ))
    if ($LASTEXITCODE -ne 0) {
        $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        try {
            if ($null -eq $process -or $process.HasExited) {
                return $true
            }
        }
        finally {
            if ($null -ne $process) {
                $process.Dispose()
            }
        }
        throw "Unable to verify local OCI registry process $ProcessId before cleanup."
    }

    $identityVariable = "LUNAPACK_OCI_FIXTURE_IDENTITY=$ProcessIdentity"
    return (($processEnvironment -join [Environment]::NewLine).Contains(
        $identityVariable,
        [StringComparison]::Ordinal
    ))
}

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
$pathComparison = if ($IsWindows) {
    [System.StringComparison]::OrdinalIgnoreCase
}
else {
    [System.StringComparison]::Ordinal
}
if (-not [string]::Equals(
    $fixturePath,
    $stateRoot,
    $pathComparison
)) {
    throw 'OCI registry fixture state points outside the requested state directory.'
}
$binaryPath = [System.IO.Path]::GetFullPath([string]$state.RegistryBinaryPath)
$fixturePrefix = $fixturePath.TrimEnd(
    [System.IO.Path]::DirectorySeparatorChar,
    [System.IO.Path]::AltDirectorySeparatorChar
) + [System.IO.Path]::DirectorySeparatorChar
if (-not $binaryPath.StartsWith($fixturePrefix, $pathComparison)) {
    throw 'OCI registry fixture binary path is outside the fixture directory.'
}

$registryProcess = Get-Process -Id ([int]$state.ProcessId) -ErrorAction SilentlyContinue
if ($null -ne $registryProcess) {
    try {
        if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
            [System.Runtime.InteropServices.OSPlatform]::Windows
        )) {
            $startTicks = $registryProcess.StartTime.ToUniversalTime().Ticks
            $isExpectedProcess = $startTicks -eq [long]$state.ProcessStartTimeUtcTicks
        }
        else {
            $processIdentity = [string]$state.ProcessIdentity
            if ([string]::IsNullOrWhiteSpace($processIdentity)) {
                throw "OCI registry process identity is missing: $statePath"
            }
            $isExpectedProcess = Test-UnixProcessIdentity `
                -ProcessId $registryProcess.Id `
                -ProcessIdentity $processIdentity
        }

        if ($isExpectedProcess) {
            if (-not $registryProcess.HasExited) {
                $registryProcess.Kill($true)
                if (-not $registryProcess.WaitForExit(10000)) {
                    throw "Local OCI registry process $($state.ProcessId) did not stop."
                }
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
