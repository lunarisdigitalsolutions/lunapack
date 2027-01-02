#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Image
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if ($Image -notmatch '\A[a-zA-Z0-9][a-zA-Z0-9._:/@-]*\z') {
    Write-Host 'Provide a local Docker image name, tag, or ID.'
    exit 2
}
if (-not (Get-Command trivy -CommandType Application -ErrorAction SilentlyContinue)) {
    Write-Host 'Install Trivy 0.77.0 and put it on PATH.'
    exit 2
}

# Keep findings distinct from failures to read the image or update the database.
& trivy image --config= --ignorefile= --disable-telemetry --skip-version-check `
    --image-src docker --scanners vuln --pkg-types os,library `
    --severity HIGH,CRITICAL --exit-code 10 -- $Image
switch ($LASTEXITCODE) {
    0 { exit 0 }
    10 { exit 1 }
    default {
        Write-Host 'Trivy could not complete the image scan.'
        exit 2
    }
}
