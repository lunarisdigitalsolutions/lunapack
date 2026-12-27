#requires -Version 7.0

<#
.SYNOPSIS
  Scans this repository for secrets with Gitleaks.

.DESCRIPTION
  Runs a pinned version of Gitleaks with the configuration in .gitleaks.toml.
  The first run downloads the program from the official release into the
  folder .tools/gitleaks and checks its SHA-256 checksum. Later runs need no
  network.

  The script ends with exit code 0 when no secret was found, with 1 when
  Gitleaks reported a finding, and with 2 when the scan could not run, for
  example because Gitleaks could not read .gitleaks.toml.

.PARAMETER Scope
  What to scan. "history" is every commit of the Git repository and is the
  default. "staged" is what is staged for the next commit.

.PARAMETER Arguments
  Further arguments for Gitleaks, such as --log-opts. The script sets
  --exit-code itself and does not accept it.

.EXAMPLE
  ./eng/security/secret-scan.ps1

.EXAMPLE
  ./eng/security/secret-scan.ps1 -Scope staged

.EXAMPLE
  ./eng/security/secret-scan.ps1 --log-opts "origin/main..HEAD"
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [ValidateSet('history', 'staged')]
    [string] $Scope = 'history',

    [Parameter(ValueFromRemainingArguments)]
    [string[]] $Arguments = @()
)

$ErrorActionPreference = 'Stop'

# The Gitleaks release and the SHA-256 checksums of its archives, taken from
# the file gitleaks_8.30.1_checksums.txt of that release. Change the version
# and every checksum together.
$version = '8.30.1'
$checksums = @{
    'darwin_arm64.tar.gz' = 'b40ab0ae55c505963e365f271a8d3846efbc170aa17f2607f13df610a9aeb6a5'
    'darwin_x64.tar.gz'   = 'dfe101a4db2255fc85120ac7f3d25e4342c3c20cf749f2c20a18081af1952709'
    'linux_arm64.tar.gz'  = 'e4a487ee7ccd7d3a7f7ec08657610aa3606637dab924210b3aee62570fb4b080'
    'linux_x64.tar.gz'    = '551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb'
    'windows_arm64.zip'   = 'b95f5e4f5c425cedca7ee203d9afd29597e692c4924a12ed42f970537c72cc0f'
    'windows_x64.zip'     = 'd29144deff3a68aa93ced33dddf84b7fdc26070add4aa0f4513094c8332afc4e'
}

# Exit code for a scan that could not run, as opposed to a finding.
$scanError = 2

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path

# Returns the archive name part for this computer, such as "linux_x64.tar.gz".
function Get-ArchiveKey {
    $system = if ($IsWindows) { 'windows' } elseif ($IsMacOS) { 'darwin' } elseif ($IsLinux) { 'linux' } else { '' }
    $architecture = switch ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture) {
        'X64' { 'x64' }
        'Arm64' { 'arm64' }
        default { '' }
    }
    $extension = $IsWindows ? 'zip' : 'tar.gz'
    $key = "${system}_$architecture.$extension"
    if (-not $checksums.ContainsKey($key)) {
        throw "Gitleaks $version has no pinned download for this operating system and processor."
    }
    return $key
}

# Returns the path of the Gitleaks program, and downloads it when it is not
# there yet.
function Get-Gitleaks {
    $key = Get-ArchiveKey
    $folder = Join-Path $root ".tools/gitleaks/$version"
    $program = Join-Path $folder ($IsWindows ? 'gitleaks.exe' : 'gitleaks')
    if (Test-Path -LiteralPath $program -PathType Leaf) {
        return $program
    }

    $archiveName = "gitleaks_${version}_$key"
    $address = "https://github.com/gitleaks/gitleaks/releases/download/v$version/$archiveName"
    $work = Join-Path $root ".tools/gitleaks/$version.$PID.tmp"
    $null = New-Item -ItemType Directory -Path $work -Force
    try {
        $archive = Join-Path $work $archiveName
        Write-Host "secret-scan: downloading version $version from $address"
        try {
            $ProgressPreference = 'SilentlyContinue'
            Invoke-WebRequest -Uri $address -OutFile $archive -MaximumRetryCount 2 -RetryIntervalSec 2
        }
        catch {
            throw "the download of $address failed: $($_.Exception.Message)"
        }
        $actual = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -cne $checksums[$key]) {
            throw "the SHA-256 checksum of $archiveName is $actual, and the pinned checksum is $($checksums[$key]). The file was not used."
        }
        if ($key.EndsWith('.zip')) {
            Expand-Archive -LiteralPath $archive -DestinationPath $work
        }
        else {
            & tar -xzf $archive -C $work
            if ($LASTEXITCODE -ne 0) {
                throw "'tar' could not unpack $archiveName."
            }
        }
        $null = New-Item -ItemType Directory -Path $folder -Force
        Move-Item -LiteralPath (Join-Path $work (Split-Path -Leaf $program)) -Destination $program -Force
    }
    finally {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
    return $program
}

try {
    if (-not (Get-Command -Name git -CommandType Application -ErrorAction SilentlyContinue)) {
        throw "the scan needs Git, and the 'git' command was not found."
    }
    $inside = & git -C $root rev-parse --is-inside-work-tree 2> $null
    if ($LASTEXITCODE -ne 0 -or $inside -ne 'true') {
        throw "the scan needs a Git repository, and '$root' is not inside one."
    }
    $gitleaks = Get-Gitleaks
}
catch {
    Write-Host "secret-scan: $($_.Exception.Message)"
    exit $scanError
}

# The script decides the exit code of a finding, so that a finding and an
# error of Gitleaks cannot be mixed up. An argument that sets another code
# could turn a finding into a success.
if ($Arguments | Where-Object { $_ -match '^--exit-code(=|$)' }) {
    Write-Host 'secret-scan: do not pass --exit-code. The script sets it, and its own exit codes are 0, 1 and 2.'
    exit $scanError
}

# Gitleaks ends with this code for a finding. It uses 1 for its own errors,
# such as a configuration that it cannot read.
$findingCode = 3

# "--verbose" prints each finding with its file, line and fingerprint, and
# "--redact" keeps the secret itself out of the output.
$options = @('git', '--no-banner', '--redact', '--verbose', '--exit-code', "$findingCode")
if ($env:NO_COLOR -or [Console]::IsOutputRedirected) {
    $options += '--no-color'
}
if ($Scope -eq 'staged') {
    $options += @('--pre-commit', '--staged')
}
$configuration = Join-Path $root '.gitleaks.toml'
if (Test-Path -LiteralPath $configuration -PathType Leaf) {
    $options += @('--config', $configuration)
}

$code = $null
$startError = ''
Push-Location -LiteralPath $root
try {
    if ((Get-Item -LiteralPath $gitleaks).Length -eq 0) {
        throw 'the file is empty.'
    }
    & $gitleaks @options @Arguments
    $code = $LASTEXITCODE
}
catch {
    # The program could not be started at all, for example because the file
    # in .tools/ is empty or damaged.
    $startError = $_.Exception.Message
}
finally {
    Pop-Location
}

if ($startError -or $null -eq $code) {
    Write-Host "secret-scan: the scan could not run. The Gitleaks program in .tools/gitleaks could not be started: $(($startError -split '\r?\n')[0])"
    Write-Host 'secret-scan: delete the folder .tools/gitleaks and run the scan again.'
    exit $scanError
}
if ($code -eq 0) {
    exit 0
}
if ($code -eq $findingCode) {
    Write-Host 'secret-scan: the scan found a secret. Revoke it and replace it. See .gitleaks.toml for how to allow a value that is not a secret.'
    exit 1
}
Write-Host "secret-scan: the scan could not run. Gitleaks ended with exit code $code, which is an error and not a finding. Its message is above."
Write-Host 'secret-scan: check .gitleaks.toml and the arguments. When the program itself is damaged, delete the folder .tools/gitleaks and run the scan again.'
exit $scanError
