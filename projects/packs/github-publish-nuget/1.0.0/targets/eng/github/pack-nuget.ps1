#requires -Version 7.4

# Checks the Release build of one library. Only the separate GitHub job publishes.
[CmdletBinding()]
param([switch] $ForPublication)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location -LiteralPath (Join-Path $PSScriptRoot '../..')

function Get-Baseline([string] $Id, [version] $Version, [string] $Folder) {
    if ($Id -eq 'Example.Library') {
        if ($ForPublication) { throw 'Replace the example package ID and review the package metadata first.' }
        return
    }

    $name = $Id.ToLowerInvariant()
    $feed = "https://api.nuget.org/v3-flatcontainer/$name"
    $index = Invoke-RestMethod -Uri "$feed/index.json" -SkipHttpErrorCheck -StatusCodeVariable status
    if ($status -eq 404) { return }
    if ($status -ne 200) { throw "NuGet returned HTTP $status for $Id." }
    if (!$index.versions) { throw "Missing version list for $Id." }
    $latest = $index.versions | Where-Object { $_ -notmatch '-' } |
        ForEach-Object { [version] $_ } | Sort-Object -Descending | Select-Object -First 1
    if (!$latest) { return }
    if ($Version -lt $latest) { throw "$Id $Version is older than $latest." }
    if ($ForPublication -and $Version -eq $latest) { throw "$Id $Version is already published." }
    if ($Version.Major -gt $latest.Major) { return }

    Write-Host "Checking the public API against $Id $latest."
    $path = Join-Path $Folder 'baseline.nupkg'
    Invoke-WebRequest -Uri "$feed/$latest/$name.$latest.nupkg" -OutFile $path
    return $path
}

function Test-Contents([string] $Path, $Project) {
    $assembly = "lib/$($Project.TargetFramework)/$($Project.AssemblyName)"
    $expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $expected.UnionWith([string[]]@(
        '_rels/.rels', '[Content_Types].xml', 'package/services/metadata/core-properties/nuget.psmdcp',
        "$($Project.PackageId).nuspec", "$assembly.dll", "$assembly.xml", 'PACKAGE.md'
    ))
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        foreach ($entry in $archive.Entries) {
            Write-Host $entry.FullName
            if (!$expected.Remove($entry.FullName)) { throw "Unexpected package entry: $($entry.FullName)" }
        }
        if ($expected.Count) { throw "Missing package entries: $($expected -join ', ')" }
    }
    finally { $archive.Dispose() }
}

$projects = @(Get-ChildItem -Path 'src/*/*.csproj' -File)
if ($projects.Count -ne 1) { throw 'Expected one library project under src/<name>/.' }
$path = $projects[0].FullName
$query = dotnet msbuild $path -p:Configuration=Release -getProperty:PackageId,PackageVersion,TargetFramework,AssemblyName,IsPackable
$project = ($query | ConvertFrom-Json).Properties
$id = $project.PackageId
if ($project.IsPackable -ne 'true' -or !$project.TargetFramework) { throw 'Expected a packable library with one target framework.' }
if ($id.Length -gt 100 -or $id -notmatch '\A[a-zA-Z0-9]+([._-][a-zA-Z0-9]+)*\z') { throw "Invalid package ID: $id" }
if ($project.PackageVersion -notmatch '\A(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}\z') {
    throw 'Use a stable package version in major.minor.patch form.'
}
$version = [version] $project.PackageVersion
$output = 'artifacts/nuget'
if (Test-Path -LiteralPath $output) { throw "Move the previous $output directory before packing again." }

$work = [IO.Directory]::CreateTempSubdirectory('nuget-').FullName
try {
    $baseline = Get-Baseline $id $version $work
    $options = @('-p:EnablePackageValidation=true')
    if ($baseline) { $options += "-p:PackageValidationBaselinePath=$baseline" }
    dotnet pack $path -c Release --no-build --output $work @options
    $package = Join-Path $work "$id.$version.nupkg"
    Test-Contents $package $project
    dotnet tool run dotnet-CycloneDX -- $path --disable-package-restore --set-name $id --set-version $version --set-type Library --output-format Json --output $work

    $null = New-Item -ItemType Directory -Path $output
    Copy-Item -LiteralPath $package, (Join-Path $work 'bom.json') -Destination $output
}
finally { Remove-Item -LiteralPath $work -Force -Recurse }
