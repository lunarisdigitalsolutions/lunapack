#requires -Version 7.0

<#
.SYNOPSIS
  Checks the dependencies of this repository for known vulnerabilities.

.DESCRIPTION
  Asks the package registries for published advisories, with the tools of each
  ecosystem:

  - npm, for every package-lock.json or npm-shrinkwrap.json: "npm audit".
  - NuGet, for every solution, and for every project that no solution
    contains: "dotnet restore", then "dotnet list package --vulnerable" for
    direct and transitive packages.

  An ecosystem without such a file is not scanned. The scan needs the network.

  A finding of severity high or critical ends the script with exit code 1.
  Findings of lower severity are listed and do not change the exit code. Exit
  code 2 means that a scan could not run, for example because a registry did
  not answer, or because a package.json lists dependencies and has no
  package-lock.json. Without a file to scan, the script succeeds and says so.

  The file dependency-scan-exceptions.json next to this script lists the
  advisories that the project decided to accept for a time. Each entry needs
  a reason and a date on which it expires.

.EXAMPLE
  ./eng/security/dependency-scan.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

# Exit code for a scan that could not run, as opposed to a finding.
$scanError = 2

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$exceptionsFile = Join-Path $PSScriptRoot 'dependency-scan-exceptions.json'
$blocking = @('high', 'critical')
$order = @('critical', 'high', 'moderate', 'low', 'info')
$advisoryPattern = '(?i)GHSA(-[0-9a-z]{4}){3}'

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

# Returns the exceptions that the project accepts today, by advisory.
function Get-AcceptedAdvisories {
    $accepted = @{}
    if (-not (Test-Path -LiteralPath $exceptionsFile -PathType Leaf)) {
        return $accepted
    }
    try {
        $document = Get-Content -LiteralPath $exceptionsFile -Raw | ConvertFrom-Json
    }
    catch {
        throw "dependency-scan-exceptions.json is not valid JSON: $($_.Exception.Message)"
    }
    $today = [datetime]::UtcNow.Date
    foreach ($entry in @($document.exceptions)) {
        if ($null -eq $entry) {
            continue
        }
        $advisory = "$($entry.advisory)".Trim()
        $reason = "$($entry.reason)".Trim()
        if (-not $advisory -or -not $reason) {
            throw 'every entry in dependency-scan-exceptions.json needs an "advisory", a "reason" and an "expires" date.'
        }
        # The registries name an advisory by its GHSA identifier. A CVE
        # identifier would never match a finding, so it is not accepted.
        if ($advisory -notmatch "^$advisoryPattern`$" -and $advisory -notmatch '^https?://') {
            throw "the exception for '$advisory' does not name an advisory that the scan can match. Use the GHSA identifier that the scan prints at the end of the advisory address, such as GHSA-xxxx-xxxx-xxxx. A CVE identifier is not matched."
        }
        $text = if ($entry.PSObject.Properties['expires']) { "$($entry.expires)".Trim() } else { '' }
        if (-not $text) {
            throw "the exception for $advisory has no ""expires"" date. Every exception needs one, as YYYY-MM-DD."
        }
        $expires = [datetime]::MinValue
        if (-not [datetime]::TryParseExact($text, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture, 'None', [ref] $expires)) {
            throw "the exception for $advisory has the date '$text' in ""expires"". Write it as YYYY-MM-DD."
        }
        if ($expires -lt $today) {
            Write-Host "dependency-scan: the exception for $advisory expired on $text and is not used."
            continue
        }
        $accepted[$advisory.ToUpperInvariant()] = [pscustomobject]@{ Advisory = $advisory; Reason = $reason; Used = $false }
    }
    return $accepted
}

# Returns the GHSA identifier in an address, or the address itself.
function Get-AdvisoryId {
    param([string] $Address)

    if ($Address -match $advisoryPattern) {
        return $Matches[0].ToUpperInvariant()
    }
    return $Address
}

function New-Finding {
    param([string] $Ecosystem, [string] $Package, [string] $Severity, [string] $Address, [string] $Title)

    return [pscustomobject]@{
        Ecosystem = $Ecosystem
        Package   = $Package
        Severity  = $Severity
        Advisory  = Get-AdvisoryId $Address
        Address   = $Address
        Title     = $Title
    }
}

# Runs a program in a folder and returns its exit code and its output lines.
function Invoke-Tool {
    param([string] $Folder, [string] $Command, [string[]] $ToolArguments)

    if (-not (Get-Command -Name $Command -CommandType Application -ErrorAction SilentlyContinue)) {
        throw "the '$Command' command was not found."
    }
    $language = $env:DOTNET_CLI_UI_LANGUAGE
    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    Push-Location -LiteralPath $Folder
    try {
        $all = @(& $Command @ToolArguments 2>&1)
        $code = $LASTEXITCODE
        # What the program wrote to the error stream arrives as error records.
        $output = @($all | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" })
        $errors = @($all | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" })
        return [pscustomobject]@{ ExitCode = $code; Output = $output; Errors = $errors }
    }
    finally {
        Pop-Location
        $env:DOTNET_CLI_UI_LANGUAGE = $language
        $global:LASTEXITCODE = 0
    }
}

# Returns the JSON document in the output of a program, or nothing.
function ConvertFrom-ToolJson {
    param([string[]] $Lines)

    $text = $Lines -join "`n"
    $start = $text.IndexOf('{')
    if ($start -lt 0) {
        return $null
    }
    try {
        return $text.Substring($start) | ConvertFrom-Json
    }
    catch {
        return $null
    }
}

# Returns a few lines of what a program printed, for an error message.
function Get-ToolDetail {
    param($Result, [int] $Count = 3)

    return (@($Result.Errors) + @($Result.Output) | Where-Object { "$_".Trim() } |
            ForEach-Object { "$_".Trim() } | Select-Object -Unique -First $Count) -join ' '
}

# Returns one line for each package.json that lists dependencies which no
# lock file of npm covers. The scan cannot check such dependencies.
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
            $problems += "$manifest lists dependencies, and $prefix$other locks them. That package manager is not supported: the scan reads package-lock.json only."
        }
        elseif ($ignored) {
            $problems += "$manifest lists dependencies, and Git ignores $prefix$ignored. The scan reads the files that Git tracks, so commit the lock file."
        }
        else {
            $problems += "$manifest lists dependencies, and there is no package-lock.json next to it. Create it with 'npm install' and commit it."
        }
    }
    return $problems
}

# Returns the findings of "npm audit" for one lock file.
function Get-NpmFindings {
    param([string] $LockFile)

    $folder = Split-Path -Parent (Join-Path $root $LockFile)
    $result = Invoke-Tool -Folder $folder -Command 'npm' -ToolArguments @('audit', '--json', '--audit-level=high')
    $report = ConvertFrom-ToolJson $result.Output
    # npm also ends with exit code 1 when it could not reach the registry. Only
    # a report that lists vulnerabilities counts as an answer.
    if ($null -eq $report -or $report.PSObject.Properties['error'] -or -not $report.PSObject.Properties['vulnerabilities']) {
        $detail = ''
        if ($report) {
            # npm puts the cause into "message". "error" has a code, a summary
            # and a detail, and each of them can be empty.
            $parts = @()
            if ($report.PSObject.Properties['message']) {
                $parts += "$($report.message)"
            }
            if ($report.PSObject.Properties['error'] -and $report.error) {
                $parts += @('code', 'summary', 'detail') |
                    ForEach-Object { if ($report.error.PSObject.Properties[$_]) { "$($report.error.$_)" } }
            }
            $detail = ($parts | Where-Object { "$_".Trim() } | ForEach-Object { "$_".Trim() } | Select-Object -Unique) -join ' '
        }
        if (-not $detail) {
            $detail = Get-ToolDetail $result
        }
        throw "'npm audit' got no answer from the registry for $LockFile (exit code $($result.ExitCode)): $detail"
    }

    $findings = @{}
    foreach ($package in $report.vulnerabilities.PSObject.Properties) {
        foreach ($cause in @($package.Value.via)) {
            # A text names another package that passes the advisory on. The
            # advisory itself is listed at that package.
            if ($cause -is [string]) {
                continue
            }
            $finding = New-Finding -Ecosystem "npm ($LockFile)" -Package "$($cause.name) $($cause.range)" `
                -Severity "$($cause.severity)".ToLowerInvariant() -Address "$($cause.url)" -Title "$($cause.title)"
            $findings["$($finding.Package)|$($finding.Advisory)"] = $finding
        }
    }
    return @($findings.Values)
}

# Returns the solutions, and the projects that no solution contains.
function Get-NuGetTargets {
    param([string[]] $Files)

    $solutions = @($Files | Where-Object { $_ -match '\.slnx?$' })
    $projects = @($Files | Where-Object { $_ -match '\.(cs|fs|vb)proj$' })
    if ($solutions.Count -eq 0 -or $projects.Count -eq 0) {
        return @($solutions) + @($projects)
    }
    $contained = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($solution in $solutions) {
        $result = Invoke-Tool -Folder $root -Command 'dotnet' -ToolArguments @('sln', $solution, 'list')
        if ($result.ExitCode -ne 0) {
            # The solution could not be read. Every project is scanned on its
            # own then, and the scan of the solution reports the cause.
            return @($solutions) + @($projects)
        }
        $folder = Split-Path -Parent (Join-Path $root $solution)
        foreach ($line in $result.Output) {
            if ($line -match '\.(cs|fs|vb)proj\s*$') {
                $path = [System.IO.Path]::GetFullPath((Join-Path $folder $line.Trim().Replace('\', '/')))
                $null = $contained.Add([System.IO.Path]::GetRelativePath($root, $path).Replace('\', '/'))
            }
        }
    }
    return @($solutions) + @($projects | Where-Object { -not $contained.Contains($_) })
}

# Says whether "dotnet list package" restores the packages itself and has an
# option that turns this off, which is the case from .NET SDK 10 on.
$script:listRestores = $null
function Test-ListRestores {
    if ($null -eq $script:listRestores) {
        $help = Invoke-Tool -Folder $root -Command 'dotnet' -ToolArguments @('list', 'package', '--help')
        $script:listRestores = [bool]($help.Output -match '--no-restore')
    }
    return $script:listRestores
}

# Returns the findings of NuGet for one solution or project.
function Get-NuGetFindings {
    param([string] $Target)

    # The restore only gets the packages. Its own audit is off, so that
    # neither an audit warning that a project treats as an error nor a setting
    # that hides audit warnings changes the result.
    $restore = Invoke-Tool -Folder $root -Command 'dotnet' -ToolArguments @(
        'restore', $Target, '-tl:off', '-nologo', '-p:NuGetAudit=false'
    )
    if ($restore.ExitCode -ne 0) {
        $errors = @($restore.Output | Where-Object { $_ -match '\berror\b' } | ForEach-Object { $_.Trim() } | Select-Object -Unique -First 3)
        $detail = if ($errors.Count -gt 0) { $errors -join ' ' } else { Get-ToolDetail $restore -Count 5 }
        throw "'dotnet restore' failed for $Target (exit code $($restore.ExitCode)). $detail"
    }

    # This command asks the package sources for the advisories of every
    # restored package. It does not read NoWarn or NuGetAuditSuppress.
    $arguments = @('list', $Target, 'package', '--vulnerable', '--include-transitive', '--format', 'json')
    if (Test-ListRestores) {
        $arguments += '--no-restore'
    }
    $list = Invoke-Tool -Folder $root -Command 'dotnet' -ToolArguments $arguments
    $report = ConvertFrom-ToolJson $list.Output
    $problems = @()
    if ($report -and $report.PSObject.Properties['problems']) {
        $problems = @($report.problems | Where-Object { "$($_.level)" -eq 'error' } | ForEach-Object { "$($_.text)".Trim() })
    }
    if ($null -eq $report -or $list.ExitCode -ne 0 -or $problems.Count -gt 0 -or -not $report.PSObject.Properties['projects']) {
        $detail = if ($problems.Count -gt 0) { ($problems | Select-Object -Unique -First 3) -join ' ' } else { Get-ToolDetail $list }
        throw "NuGet could not get the advisories for $Target (exit code $($list.ExitCode)): $detail"
    }

    $findings = @{}
    foreach ($project in @($report.projects)) {
        $path = [System.IO.Path]::GetRelativePath($root, "$($project.path)").Replace('\', '/')
        if (-not $project.PSObject.Properties['frameworks']) {
            continue
        }
        foreach ($framework in @($project.frameworks)) {
            $packages = @()
            foreach ($group in @('topLevelPackages', 'transitivePackages')) {
                if ($framework.PSObject.Properties[$group]) {
                    $packages += @($framework.$group)
                }
            }
            foreach ($package in $packages) {
                if (-not $package.PSObject.Properties['vulnerabilities']) {
                    continue
                }
                foreach ($vulnerability in @($package.vulnerabilities)) {
                    $finding = New-Finding -Ecosystem "NuGet ($path)" -Package "$($package.id) $($package.resolvedVersion)" `
                        -Severity "$($vulnerability.severity)".ToLowerInvariant() -Address "$($vulnerability.advisoryurl)" -Title ''
                    $findings["$path|$($finding.Package)|$($finding.Advisory)"] = $finding
                }
            }
        }
    }
    return @($findings.Values)
}

$failures = @()
try {
    $files = Get-RepositoryFiles
    $accepted = Get-AcceptedAdvisories
    $lockFiles = @($files | Where-Object { $_ -cmatch '(^|/)(package-lock|npm-shrinkwrap)\.json$' })
    $failures += @(Get-UnlockedManifests -Files $files -LockFiles $lockFiles)
    $nugetTargets = @(Get-NuGetTargets $files)
}
catch {
    Write-Host "dependency-scan: $($_.Exception.Message)"
    exit $scanError
}

if ($lockFiles.Count -eq 0 -and $nugetTargets.Count -eq 0 -and $failures.Count -eq 0) {
    Write-Host 'dependency-scan: nothing to scan. There is no package.json with dependencies, no package-lock.json, and no solution or project file.'
    exit 0
}

$findings = @()
foreach ($lockFile in $lockFiles) {
    Write-Host "dependency-scan: npm audit for $lockFile"
    try {
        $findings += Get-NpmFindings $lockFile
    }
    catch {
        $failures += $_.Exception.Message
    }
}
foreach ($target in $nugetTargets) {
    Write-Host "dependency-scan: NuGet advisories for $target"
    try {
        $findings += Get-NuGetFindings $target
    }
    catch {
        $failures += $_.Exception.Message
    }
}

$blockers = 0
$sorted = $findings | Sort-Object { $order.IndexOf($_.Severity) }, Ecosystem, Package, Advisory
foreach ($finding in $sorted) {
    $state = 'reported'
    $exception = $accepted[$finding.Advisory.ToUpperInvariant()]
    if ($exception) {
        $exception.Used = $true
    }
    if ($finding.Severity -in $blocking) {
        if ($exception) {
            $state = "accepted: $($exception.Reason)"
        }
        else {
            $state = 'blocks'
            $blockers++
        }
    }
    $title = if ($finding.Title) { " $($finding.Title)." } else { '' }
    Write-Host "  $($finding.Severity): $($finding.Package) in $($finding.Ecosystem).$title $($finding.Address) [$state]"
}

foreach ($failure in $failures) {
    Write-Host "dependency-scan: $failure"
}
if ($failures.Count -gt 0) {
    Write-Host 'dependency-scan: a scan could not run, so the result is not complete.'
    exit $scanError
}

# An exception that matches nothing is out of date or has a wrong identifier.
foreach ($exception in ($accepted.Values | Where-Object { -not $_.Used } | Sort-Object Advisory)) {
    Write-Host "dependency-scan: warning: the exception for $($exception.Advisory) matched no finding. Remove it from dependency-scan-exceptions.json."
}

$lower = @($findings | Where-Object { $_.Severity -notin $blocking }).Count
if ($blockers -gt 0) {
    Write-Host "dependency-scan: $blockers finding(s) of severity high or critical. Update the package, or record an exception with a reason and a date."
    exit 1
}
Write-Host "dependency-scan: no finding of severity high or critical blocks. $lower finding(s) of lower severity are listed above."
exit 0
