#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $BuildDirectory,
    [string] $Name = 'application'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$temporary = $null

function Assert-NoLinkedDirectories([string] $Path) {
    for ($directory = [IO.DirectoryInfo]::new($Path); $directory.FullName -ne $root; $directory = $directory.Parent) {
        if ($directory.Exists -and ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The input and output directories must not traverse symbolic links.'
        }
    }
}

try {
    if ($Name -notmatch '\A[a-zA-Z0-9][a-zA-Z0-9_.-]*\z') {
        throw 'Use an artifact name containing only letters, numbers, dots, underscores or dashes.'
    }
    if ([IO.Path]::IsPathRooted($BuildDirectory)) {
        throw 'Use a build directory relative to the repository root.'
    }
    $inputDirectory = [IO.Path]::GetFullPath($BuildDirectory, $root)
    $relative = [IO.Path]::GetRelativePath($root, $inputDirectory)
    if ($relative -eq '.' -or $relative -eq '..' -or $relative -match '^\.\.[\\/]' -or [IO.Path]::IsPathRooted($relative)) {
        throw 'Use a build directory below the repository root.'
    }
    $outputDirectory = Join-Path $root 'artifacts/sbom'
    $outputRelative = [IO.Path]::GetRelativePath($inputDirectory, $outputDirectory)
    if ($outputRelative -ne '..' -and $outputRelative -notmatch '^\.\.[\\/]') {
        throw 'The build directory must not contain artifacts/sbom.'
    }
    if ($relative -match '^artifacts[\\/]sbom(?:[\\/]|$)') {
        throw 'Use build outputs other than artifacts/sbom as input.'
    }
    Assert-NoLinkedDirectories $inputDirectory
    Assert-NoLinkedDirectories $outputDirectory
    if (-not (Test-Path -LiteralPath $inputDirectory -PathType Container) -or
        -not (Get-ChildItem -LiteralPath $inputDirectory -Force | Select-Object -First 1)) {
        throw 'The build directory is missing or empty. Build the artifact before generating its SBOM.'
    }
    if (-not (Get-Command trivy -CommandType Application -ErrorAction SilentlyContinue)) {
        throw 'Install Trivy 0.77.0 and put it on PATH.'
    }

    [void] [IO.Directory]::CreateDirectory($outputDirectory)
    $output = Join-Path $outputDirectory "$Name.cdx.json"
    $temporary = Join-Path $outputDirectory ".$Name-$([guid]::NewGuid()).json"
    if (Test-Path -LiteralPath $output -PathType Leaf) {
        Remove-Item -LiteralPath $output -Force
    }

    & trivy fs --config= --ignorefile= --disable-telemetry --skip-version-check --format cyclonedx `
        --output $temporary -- $inputDirectory *> $null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $temporary -PathType Leaf)) {
        throw 'Trivy could not generate the SBOM. Check the installed version and local scanner diagnostics.'
    }
    try {
        $bom = Get-Content -LiteralPath $temporary -Raw | ConvertFrom-Json -AsHashtable
        if ($bom.bomFormat -cne 'CycloneDX' -or -not $bom.specVersion) {
            throw 'Unexpected SBOM format.'
        }
    }
    catch {
        throw 'Trivy did not write a valid CycloneDX document.'
    }
    Move-Item -LiteralPath $temporary -Destination $output -Force
    Write-Host "Generated artifacts/sbom/$Name.cdx.json."
}
catch {
    Write-Host "SBOM generation failed: $($_.Exception.Message)"
    exit 2
}
finally {
    if ($temporary -and (Test-Path -LiteralPath $temporary -PathType Leaf)) {
        Remove-Item -LiteralPath $temporary -Force
    }
}
