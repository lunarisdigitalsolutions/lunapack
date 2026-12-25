#requires -Version 7.0

<#
.SYNOPSIS
  Checks the licences of the dependencies against the licence policy.

.DESCRIPTION
  Reads the licence that each package states about itself and compares it
  with license-policy.json next to this script:

  - npm, for every package-lock.json or npm-shrinkwrap.json: the "license"
    value of each package in the lock file, or in the installed package when
    the lock file has none.
  - NuGet, for every project: the licence in the .nuspec file of each direct
    and transitive package. The script runs "dotnet restore" first, which
    needs the network unless the packages are in the local cache.

  The script uses no further tool. It does not read licence texts.

  A package passes when its SPDX licence expression is satisfied by the
  "allowed" list of the policy, or when the policy has an exception for the
  package. Exit code 1 means that a package did not pass. Exit code 2 means
  that the check could not run, for example because a package.json lists
  dependencies and has no package-lock.json. Without a file to check, the
  script succeeds and says so.

.EXAMPLE
  ./eng/security/license-check.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

# Exit code for a check that could not run, as opposed to a finding.
$checkError = 2

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$policyFile = Join-Path $PSScriptRoot 'license-policy.json'

# Returns the files of the repository, relative to the root, with forward
# slashes: the files that Git tracks and the new files that Git does not
# ignore. Without Git these are all files outside of package and build folders.
function Get-RepositoryFiles {
    $inGit = $false
    if (Get-Command -Name git -CommandType Application -ErrorAction SilentlyContinue) {
        $inside = & git -C $root rev-parse --is-inside-work-tree 2> $null
        $inGit = $LASTEXITCODE -eq 0 -and $inside -eq 'true'
    }
    if ($inGit) {
        # Git prints paths as UTF-8, and "-z" stops it from quoting them.
        $encoding = [Console]::OutputEncoding
        [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
        try {
            $output = & git -C $root ls-files --cached --others --exclude-standard -z
        }
        finally {
            [Console]::OutputEncoding = $encoding
        }
        if ($LASTEXITCODE -ne 0) {
            throw "'git ls-files' failed with exit code $LASTEXITCODE."
        }
        $files = ($output -join "`n") -split "`0"
    }
    else {
        $files = Get-ChildItem -LiteralPath $root -Recurse -File -Force |
            ForEach-Object { [System.IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/') }
    }
    $global:LASTEXITCODE = 0
    return @(
        $files |
            Where-Object { $_ -and $_ -cnotmatch '(^|/)(node_modules|bin|obj)/' } |
            Where-Object { Test-Path -LiteralPath (Join-Path $root $_) -PathType Leaf } |
            Sort-Object -Unique
    )
}

function Read-Policy {
    if (-not (Test-Path -LiteralPath $policyFile -PathType Leaf)) {
        throw 'the licence policy eng/security/license-policy.json is missing.'
    }
    try {
        $document = Get-Content -LiteralPath $policyFile -Raw | ConvertFrom-Json
    }
    catch {
        throw "license-policy.json is not valid JSON: $($_.Exception.Message)"
    }
    $allowed = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($identifier in @($document.allowed)) {
        if ("$identifier".Trim()) {
            $null = $allowed.Add("$identifier".Trim())
        }
    }
    $addresses = @{}
    if ($document.PSObject.Properties['licenseUrls'] -and $document.licenseUrls) {
        foreach ($entry in $document.licenseUrls.PSObject.Properties) {
            $addresses[$entry.Name.Trim()] = "$($entry.Value)".Trim()
        }
    }
    $exceptions = @()
    foreach ($entry in @($document.exceptions)) {
        if ($null -eq $entry) {
            continue
        }
        $package = "$($entry.package)".Trim()
        $reason = "$($entry.reason)".Trim()
        if (-not $package -or -not $reason) {
            throw 'every entry in "exceptions" of license-policy.json needs a "package" and a "reason".'
        }
        $version = if ($entry.PSObject.Properties['version']) { "$($entry.version)".Trim() } else { '' }
        $exceptions += [pscustomobject]@{ Package = $package; Version = $version; Reason = $reason }
    }
    return [pscustomobject]@{ Allowed = $allowed; Addresses = $addresses; Exceptions = $exceptions }
}

# Says whether the allowed list satisfies an SPDX licence expression. "OR"
# needs one side, "AND" needs both. An expression that cannot be read is not
# satisfied.
function Test-LicenseExpression {
    param([string] $Expression, [System.Collections.Generic.HashSet[string]] $Allowed)

    $tokens = @([regex]::Matches($Expression, '\(|\)|[^\s()]+') | ForEach-Object { $_.Value })
    if ($tokens.Count -eq 0) {
        return $false
    }
    $state = @{ Position = 0; Valid = $true }

    $atom = $null
    $conjunction = $null
    $alternative = {
        $result = & $conjunction
        while ($state.Position -lt $tokens.Count -and $tokens[$state.Position] -ceq 'OR') {
            $state.Position++
            $other = & $conjunction
            $result = $result -or $other
        }
        return $result
    }
    $conjunction = {
        $result = & $atom
        while ($state.Position -lt $tokens.Count -and $tokens[$state.Position] -ceq 'AND') {
            $state.Position++
            $other = & $atom
            $result = $result -and $other
        }
        return $result
    }
    $atom = {
        if ($state.Position -ge $tokens.Count) {
            $state.Valid = $false
            return $false
        }
        $token = $tokens[$state.Position++]
        if ($token -eq '(') {
            $result = & $alternative
            if ($state.Position -ge $tokens.Count -or $tokens[$state.Position] -ne ')') {
                $state.Valid = $false
                return $false
            }
            $state.Position++
            return $result
        }
        if ($token -in @(')', 'AND', 'OR', 'WITH')) {
            $state.Valid = $false
            return $false
        }
        $identifier = $token
        if ($state.Position -lt $tokens.Count -and $tokens[$state.Position] -ceq 'WITH') {
            if ($state.Position + 1 -ge $tokens.Count) {
                $state.Valid = $false
                return $false
            }
            # A licence with an exception must be on the list in this form.
            $identifier = "$token WITH $($tokens[$state.Position + 1])"
            $state.Position += 2
            return $Allowed.Contains($identifier)
        }
        # "MIT+" means this version or a later one.
        return $Allowed.Contains($identifier) -or
            ($identifier.EndsWith('+') -and $Allowed.Contains($identifier.TrimEnd('+')))
    }

    $satisfied = & $alternative
    return $state.Valid -and $state.Position -eq $tokens.Count -and $satisfied
}

function New-Package {
    param([string] $Ecosystem, [string] $Name, [string] $Version, [string] $License, [string] $Note = '')

    return [pscustomobject]@{ Ecosystem = $Ecosystem; Name = $Name; Version = $Version; License = $License; Note = $Note }
}

# Returns the licence that a package.json states, also in the two forms that
# older packages use.
function Get-ManifestLicense {
    param($Manifest)

    if ($Manifest.PSObject.Properties['license'] -and $Manifest.license) {
        if ($Manifest.license -is [string]) {
            return $Manifest.license
        }
        if ($Manifest.license.PSObject.Properties['type']) {
            return "$($Manifest.license.type)"
        }
    }
    if ($Manifest.PSObject.Properties['licenses'] -and $Manifest.licenses) {
        $types = @($Manifest.licenses | ForEach-Object { if ($_ -is [string]) { $_ } else { "$($_.type)" } } | Where-Object { $_ })
        if ($types.Count -eq 1) {
            return $types[0]
        }
        if ($types.Count -gt 1) {
            return "($($types -join ' OR '))"
        }
    }
    return ''
}

# Returns one line for each package.json that lists dependencies which no
# lock file of npm covers. The check cannot read the licences of such dependencies.
function Get-UnlockedManifests {
    param([string[]] $Files, [string[]] $LockFiles)

    $problems = @()
    $workspaces = @{}
    foreach ($manifest in @($Files | Where-Object { $_ -cmatch '(^|/)package\.json$' })) {
        $folder = if ($manifest.Contains('/')) { $manifest.Substring(0, $manifest.LastIndexOf('/')) } else { '' }
        $prefix = if ($folder) { "$folder/" } else { '' }
        if ($LockFiles | Where-Object { $_ -in @("${prefix}package-lock.json", "${prefix}npm-shrinkwrap.json") }) {
            continue
        }
        try {
            $document = Get-Content -LiteralPath (Join-Path $root $manifest) -Raw | ConvertFrom-Json -AsHashtable
        }
        catch {
            $problems += "$manifest is not valid JSON, so its dependencies could not be read."
            continue
        }
        $count = 0
        foreach ($group in @('dependencies', 'devDependencies', 'optionalDependencies', 'peerDependencies')) {
            if ($document -is [System.Collections.IDictionary] -and $document[$group] -is [System.Collections.IDictionary]) {
                $count += $document[$group].Count
            }
        }
        if ($count -eq 0) {
            continue
        }
        # A workspace has no lock file of its own. The lock file of a folder
        # above lists it.
        $covered = $false
        foreach ($lockFile in $LockFiles) {
            $lockFolder = if ($lockFile.Contains('/')) { $lockFile.Substring(0, $lockFile.LastIndexOf('/') + 1) } else { '' }
            if (-not $prefix.StartsWith($lockFolder, [System.StringComparison]::Ordinal)) {
                continue
            }
            if (-not $workspaces.ContainsKey($lockFile)) {
                try {
                    $lock = Get-Content -LiteralPath (Join-Path $root $lockFile) -Raw | ConvertFrom-Json -AsHashtable
                    $workspaces[$lockFile] = if ($lock['packages'] -is [System.Collections.IDictionary]) { @($lock['packages'].Keys) } else { @() }
                }
                catch {
                    $workspaces[$lockFile] = @()
                }
            }
            if ($workspaces[$lockFile] -ccontains $folder.Substring($lockFolder.Length)) {
                $covered = $true
                break
            }
        }
        if ($covered) {
            continue
        }
        $directory = Join-Path $root $folder
        $other = @('pnpm-lock.yaml', 'yarn.lock') | Where-Object { Test-Path -LiteralPath (Join-Path $directory $_) -PathType Leaf } | Select-Object -First 1
        $ignored = @('package-lock.json', 'npm-shrinkwrap.json') | Where-Object { Test-Path -LiteralPath (Join-Path $directory $_) -PathType Leaf } | Select-Object -First 1
        if ($other) {
            $problems += "$manifest lists dependencies, and $prefix$other locks them. That package manager is not supported: the check reads package-lock.json only."
        }
        elseif ($ignored) {
            $problems += "$manifest lists dependencies, and Git ignores $prefix$ignored. The check reads the files that Git tracks, so commit the lock file."
        }
        else {
            $problems += "$manifest lists dependencies, and there is no package-lock.json next to it. Create it with 'npm install' and commit it."
        }
    }
    return $problems
}

# Returns the packages that one npm lock file lists.
function Get-NpmPackages {
    param([string] $LockFile)

    $path = Join-Path $root $LockFile
    $lock = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
    if (-not $lock.ContainsKey('packages')) {
        throw "$LockFile has no ""packages"" list. Write it again with npm 7 or later."
    }
    $folder = Split-Path -Parent $path
    $packages = @()
    foreach ($key in $lock['packages'].Keys) {
        $entry = $lock['packages'][$key]
        # The root, workspace folders and links to them are the project itself.
        $index = $key.LastIndexOf('node_modules/')
        if ($index -lt 0 -or ($entry.ContainsKey('link') -and $entry['link'])) {
            continue
        }
        $name = if ($entry.ContainsKey('name')) { "$($entry['name'])" } else { $key.Substring($index + 'node_modules/'.Length) }
        $license = if ($entry.ContainsKey('license')) { "$($entry['license'])" } else { '' }
        $note = ''
        if (-not $license) {
            # npm writes no licence into the lock file for a package that
            # states it in an older form. The installed package still has it.
            $manifest = Join-Path $folder "$key/package.json"
            if (Test-Path -LiteralPath $manifest -PathType Leaf) {
                $license = Get-ManifestLicense (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json)
            }
            else {
                $note = ' in the lock file, and the package is not installed, so its package.json was not read'
            }
        }
        $packages += New-Package -Ecosystem "npm, $LockFile" -Name $name -Version "$($entry['version'])" -License $license -Note $note
    }
    return $packages
}

# Runs dotnet in the repository root and returns its exit code and its output.
function Invoke-Dotnet {
    param([string[]] $DotnetArguments)

    if (-not (Get-Command -Name dotnet -CommandType Application -ErrorAction SilentlyContinue)) {
        throw "the 'dotnet' command was not found."
    }
    $language = $env:DOTNET_CLI_UI_LANGUAGE
    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    Push-Location -LiteralPath $root
    try {
        $output = & dotnet @DotnetArguments 2>&1 | ForEach-Object { "$_" }
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = @($output) }
    }
    finally {
        Pop-Location
        $env:DOTNET_CLI_UI_LANGUAGE = $language
        $global:LASTEXITCODE = 0
    }
}

# Returns the licence that a .nuspec file states.
function Get-NuspecLicense {
    param([string] $Path, [hashtable] $Addresses)

    $metadata = ([xml](Get-Content -LiteralPath $Path -Raw)).package.metadata
    $license = $metadata['license']
    if ($license -and $license.GetAttribute('type') -eq 'expression') {
        return $license.InnerText.Trim()
    }
    $address = if ($metadata['licenseUrl']) { $metadata['licenseUrl'].InnerText.Trim() } else { '' }
    if ($address -match '^https://licenses\.nuget\.org/(.+)$') {
        return [uri]::UnescapeDataString($Matches[1])
    }
    if ($address -and $Addresses.ContainsKey($address)) {
        return $Addresses[$address]
    }
    if ($license) {
        return "licence file $($license.InnerText.Trim())"
    }
    return $address
}

# Returns the direct and transitive packages of one project.
function Get-NuGetPackages {
    param([string] $Project, [hashtable] $Addresses)

    # The check reads licences. The audit of NuGet is the task of the dependency
    # scan, and a project that treats its warnings as errors must not stop
    # this restore.
    $restore = Invoke-Dotnet @('restore', $Project, '-tl:off', '-nologo', '-p:NuGetAudit=false')
    if ($restore.ExitCode -ne 0) {
        $errors = @($restore.Output | Where-Object { $_ -match '\berror\b' } | Select-Object -First 3)
        if ($errors.Count -eq 0) {
            $errors = @($restore.Output | Select-Object -Last 5)
        }
        throw "'dotnet restore' failed for $Project (exit code $($restore.ExitCode)). $($errors -join ' ')"
    }
    $assets = Join-Path (Split-Path -Parent (Join-Path $root $Project)) 'obj/project.assets.json'
    if (-not (Test-Path -LiteralPath $assets -PathType Leaf)) {
        # The project writes its build files to another folder.
        $query = Invoke-Dotnet @('msbuild', $Project, '-getProperty:ProjectAssetsFile', '-nologo')
        $assets = "$($query.Output | Select-Object -Last 1)".Trim()
        if ($query.ExitCode -ne 0 -or -not $assets -or -not (Test-Path -LiteralPath $assets -PathType Leaf)) {
            throw "the file project.assets.json of $Project was not found after the restore."
        }
    }
    $document = Get-Content -LiteralPath $assets -Raw | ConvertFrom-Json -AsHashtable
    $folders = @($document['packageFolders'].Keys)
    $packages = @()
    foreach ($key in $document['libraries'].Keys) {
        $library = $document['libraries'][$key]
        if ($library['type'] -ne 'package') {
            continue
        }
        $name, $version = $key -split '/', 2
        $nuspec = @($library['files'] | Where-Object { $_ -like '*.nuspec' })[0]
        $license = ''
        foreach ($folder in $folders) {
            $path = Join-Path $folder "$($library['path'])/$nuspec"
            if ($nuspec -and (Test-Path -LiteralPath $path -PathType Leaf)) {
                $license = Get-NuspecLicense -Path $path -Addresses $Addresses
                break
            }
        }
        $packages += New-Package -Ecosystem "NuGet, $Project" -Name $name -Version $version -License $license
    }
    return $packages
}

try {
    $files = Get-RepositoryFiles
    $lockFiles = @($files | Where-Object { $_ -cmatch '(^|/)(package-lock|npm-shrinkwrap)\.json$' })
    $projects = @($files | Where-Object { $_ -match '\.(cs|fs|vb)proj$' })
    $failures = @(Get-UnlockedManifests -Files $files -LockFiles $lockFiles)
    if ($lockFiles.Count -eq 0 -and $projects.Count -eq 0 -and $failures.Count -eq 0) {
        Write-Host 'license-check: nothing to check. There is no package.json with dependencies, no package-lock.json, and no project file.'
        exit 0
    }
    $policy = Read-Policy
}
catch {
    Write-Host "license-check: $($_.Exception.Message)"
    exit $checkError
}

$packages = @()
foreach ($lockFile in $lockFiles) {
    try {
        $found = @(Get-NpmPackages $lockFile)
        Write-Host "license-check: $($found.Count) package(s) in $lockFile"
        $packages += $found
    }
    catch {
        $failures += $_.Exception.Message
    }
}
foreach ($project in $projects) {
    try {
        $found = @(Get-NuGetPackages -Project $project -Addresses $policy.Addresses)
        Write-Host "license-check: $($found.Count) package(s) in $project"
        $packages += $found
    }
    catch {
        $failures += $_.Exception.Message
    }
}

$violations = 0
$reported = @{}
foreach ($package in ($packages | Sort-Object Name, Version, Ecosystem)) {
    if ($package.License -and (Test-LicenseExpression -Expression $package.License -Allowed $policy.Allowed)) {
        continue
    }
    # A package that several projects use is reported once.
    $key = "$($package.Name)|$($package.Version)|$($package.Ecosystem -replace ',.*$', '')".ToLowerInvariant()
    if ($reported.ContainsKey($key)) {
        continue
    }
    $reported[$key] = $true
    $stated = if ($package.License) { "has the licence '$($package.License)'" } else { "states no licence$($package.Note)" }
    $exception = $policy.Exceptions |
        Where-Object { $_.Package -eq $package.Name -and (-not $_.Version -or $_.Version -eq $package.Version) } |
        Select-Object -First 1
    if ($exception) {
        Write-Host "  exception: $($package.Name) $($package.Version) ($($package.Ecosystem)) $stated. Reason: $($exception.Reason)"
        continue
    }
    Write-Host "  not allowed: $($package.Name) $($package.Version) ($($package.Ecosystem)) $stated."
    $violations++
}

foreach ($failure in $failures) {
    Write-Host "license-check: $failure"
}
if ($failures.Count -gt 0) {
    Write-Host 'license-check: a check could not run, so the result is not complete.'
    exit $checkError
}
if ($violations -gt 0) {
    Write-Host "license-check: $violations package(s) have a licence that eng/security/license-policy.json does not allow. Replace the package, allow the licence, or record an exception with a reason."
    exit 1
}
Write-Host "license-check: $($packages.Count) package(s) checked. Every licence is allowed or has an exception."
exit 0
