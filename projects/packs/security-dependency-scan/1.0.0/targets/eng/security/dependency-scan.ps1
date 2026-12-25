#requires -Version 7.0

<#
.SYNOPSIS
  Checks the dependencies of this repository for known vulnerabilities.

.DESCRIPTION
  Asks the package registries for published advisories, with the tools of each
  ecosystem:

  - npm, for every package-lock.json or npm-shrinkwrap.json: "npm audit".
  - NuGet, for every solution, or for every project when there is no
    solution: "dotnet restore" with the NuGet audit for direct and transitive
    packages.

  An ecosystem without such a file is not scanned. The scan needs the network.

  A finding of severity high or critical ends the script with exit code 1.
  Findings of lower severity are listed and do not change the exit code. Exit
  code 2 means that a scan could not run, for example because a registry did
  not answer. Without a file to scan, the script succeeds and says so.

  The file dependency-scan-exceptions.json next to this script lists the
  advisories that the project decided to accept for a time. Each entry needs
  a reason.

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

# Returns the identifiers of the advisories that the project accepts today.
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
            throw 'every entry in dependency-scan-exceptions.json needs an "advisory" and a "reason".'
        }
        if ($entry.PSObject.Properties['expires'] -and "$($entry.expires)".Trim()) {
            $expires = [datetime]::MinValue
            $text = "$($entry.expires)".Trim()
            if (-not [datetime]::TryParseExact($text, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture, 'None', [ref] $expires)) {
                throw "the exception for $advisory has the date '$text' in ""expires"". Write it as YYYY-MM-DD."
            }
            if ($expires -lt $today) {
                Write-Host "dependency-scan: the exception for $advisory expired on $text and is not used."
                continue
            }
        }
        $accepted[$advisory.ToUpperInvariant()] = $reason
    }
    return $accepted
}

# Returns the advisory identifier in an address, or the address itself.
function Get-AdvisoryId {
    param([string] $Address)

    if ($Address -match '(?i)(GHSA(-[0-9a-z]{4}){3}|CVE-\d{4}-\d+)') {
        return $Matches[1].ToUpperInvariant()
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
        $global:LASTEXITCODE = 0
    }
}

# Returns the findings of "npm audit" for one lock file.
function Get-NpmFindings {
    param([string] $LockFile)

    $folder = Split-Path -Parent (Join-Path $root $LockFile)
    $result = Invoke-Tool -Folder $folder -Command 'npm' -ToolArguments @('audit', '--json', '--audit-level=high')
    $text = $result.Output -join "`n"
    $start = $text.IndexOf('{')
    $report = $null
    if ($start -ge 0) {
        try {
            $report = $text.Substring($start) | ConvertFrom-Json
        }
        catch {
            $report = $null
        }
    }
    # npm also ends with exit code 1 when it could not reach the registry. Only
    # a report that lists vulnerabilities counts as an answer.
    if ($null -eq $report -or $report.PSObject.Properties['error'] -or -not $report.PSObject.Properties['vulnerabilities']) {
        $detail = if ($report -and $report.PSObject.Properties['error']) {
            "$($report.error.code) $($report.error.summary)".Trim()
        }
        else {
            (@($result.Errors) + @($result.Output) | Where-Object { $_.Trim() } | Select-Object -First 3) -join ' '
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

# Returns the findings of the NuGet audit for one solution or project.
function Get-NuGetFindings {
    param([string] $Target)

    $severities = @{ NU1901 = 'low'; NU1902 = 'moderate'; NU1903 = 'high'; NU1904 = 'critical' }
    $language = $env:DOTNET_CLI_UI_LANGUAGE
    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    try {
        # "--force" makes NuGet ask for the advisories again, also when the
        # packages were restored before.
        $result = Invoke-Tool -Folder $root -Command 'dotnet' -ToolArguments @(
            'restore', $Target, '--force', '-tl:off', '-nologo',
            '-p:NuGetAudit=true', '-p:NuGetAuditMode=all', '-p:NuGetAuditLevel=low'
        )
    }
    finally {
        $env:DOTNET_CLI_UI_LANGUAGE = $language
    }

    $findings = @{}
    $otherErrors = @()
    foreach ($line in $result.Output) {
        if ($line -notmatch '\b(warning|error)\s+([A-Z]+\d+)\s*:\s*(.*)$') {
            continue
        }
        $kind, $code, $message = $Matches[1], $Matches[2], $Matches[3]
        if ($code -in @('NU1900', 'NU1905')) {
            throw "NuGet could not get the advisories for ${Target}: $message"
        }
        if ($severities.ContainsKey($code)) {
            $package = if ($message -match "'([^']+)'\s+(\S+)") { "$($Matches[1]) $($Matches[2])" } else { $message }
            $address = if ($message -match '(https?://[^\s\[\]]+)') { $Matches[1] } else { '' }
            $finding = New-Finding -Ecosystem "NuGet ($Target)" -Package $package -Severity $severities[$code] `
                -Address $address -Title ''
            $findings["$($finding.Package)|$($finding.Advisory)"] = $finding
        }
        elseif ($kind -eq 'error') {
            $otherErrors += $line.Trim()
        }
    }
    # A project can turn audit warnings into errors, so a failed restore only
    # counts as a failure when something else went wrong.
    if ($result.ExitCode -ne 0 -and ($otherErrors.Count -gt 0 -or $findings.Count -eq 0)) {
        $detail = if ($otherErrors.Count -gt 0) {
            $otherErrors | Select-Object -Unique -First 3
        }
        else {
            @($result.Errors) + @($result.Output) | Where-Object { $_.Trim() } | Select-Object -Last 5
        }
        throw "'dotnet restore' failed for $Target (exit code $($result.ExitCode)). $($detail -join ' ')"
    }
    return @($findings.Values)
}

try {
    $files = Get-RepositoryFiles
    $accepted = Get-AcceptedAdvisories
}
catch {
    Write-Host "dependency-scan: $($_.Exception.Message)"
    exit $scanError
}

$lockFiles = @($files | Where-Object { $_ -cmatch '(^|/)(package-lock|npm-shrinkwrap)\.json$' })
$solutions = @($files | Where-Object { $_ -match '\.slnx?$' })
$projects = @($files | Where-Object { $_ -match '\.(cs|fs|vb)proj$' })
$nugetTargets = if ($solutions.Count -gt 0) { $solutions } else { $projects }

if ($lockFiles.Count -eq 0 -and $nugetTargets.Count -eq 0) {
    Write-Host 'dependency-scan: nothing to scan. There is no package-lock.json and no solution or project file.'
    exit 0
}

$findings = @()
$failures = @()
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
    Write-Host "dependency-scan: NuGet audit for $target"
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
    if ($finding.Severity -in $blocking) {
        if ($accepted.ContainsKey($finding.Advisory.ToUpperInvariant())) {
            $state = "accepted: $($accepted[$finding.Advisory.ToUpperInvariant()])"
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

$lower = @($findings | Where-Object { $_.Severity -notin $blocking }).Count
if ($blockers -gt 0) {
    Write-Host "dependency-scan: $blockers finding(s) of severity high or critical. Update the package, or record an exception with a reason."
    exit 1
}
Write-Host "dependency-scan: no finding of severity high or critical blocks. $lower finding(s) of lower severity are listed above."
exit 0
