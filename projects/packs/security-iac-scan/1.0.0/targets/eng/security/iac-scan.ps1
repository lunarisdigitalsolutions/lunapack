#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../infrastructure'))
$policy = Join-Path $PSScriptRoot 'iac-suppressions.json'
$relativePathPattern = '\A[^/\\:*?|"<>]+(?:/[^/\\:*?|"<>]+)*\z'

function Read-Suppressions {
    $entries = Get-Content -LiteralPath $policy -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
    if ($entries -isnot [array]) {
        throw 'IaC suppressions must be a JSON array.'
    }
    $active = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($entry in $entries) {
        if ($entry -isnot [Collections.IDictionary] -or
            $entry.id -isnot [string] -or $entry.id -cnotmatch '\A[A-Z0-9]+(?:-[A-Z0-9]+)+\z' -or
            $entry.path -isnot [string] -or $entry.path -notmatch $relativePathPattern -or
            $entry.path -match '(^|/)\.\.?(/|$)|[\x00-\x1f]' -or
            $entry.owner -isnot [string] -or [string]::IsNullOrWhiteSpace($entry.owner) -or
            $entry.reason -isnot [string] -or [string]::IsNullOrWhiteSpace($entry.reason) -or
            $entry.expires -isnot [string]) {
            throw 'Each IaC suppression needs a rule ID, exact relative path, owner, reason, and expiry (yyyy-MM-dd).'
        }
        $expires = [DateOnly]::MinValue
        if (-not [DateOnly]::TryParseExact($entry.expires, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::None, [ref] $expires) -or
            $expires -le [DateOnly]::FromDateTime([DateTime]::UtcNow)) {
            throw 'Each IaC suppression needs a valid expiry after today (UTC).'
        }
        if (-not $active.Add("$($entry.id)|$($entry.path)")) {
            throw 'Duplicate IaC suppression for the same rule and path.'
        }
    }
    return , $active
}

function Get-Definitions([string] $Directory) {
    foreach ($item in Get-ChildItem -LiteralPath $Directory -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            $path = [IO.Path]::GetRelativePath($root, $item.FullName)
            throw "Infrastructure must not contain links: $(ConvertTo-Json -Compress -InputObject $path)."
        }
        if ($item.PSIsContainer) {
            if ($item.Name -notin @('.git', '.terraform', '.bicep', 'node_modules')) {
                Get-Definitions $item.FullName
            }
        }
        elseif ($item.Extension -in @('.tf', '.bicep') -or $item.Name -like '*.tf.json' -or
            ($item.Extension -eq '.json' -and (Select-String -LiteralPath $item.FullName -Pattern 'schemas/[^/"]+/(?:managementGroup|subscription|tenant)?deploymentTemplate\.json' -Quiet))) {
            $item
        }
    }
}

function Read-ScanReport([string] $ReportPath, [string] $Type, $Targets, $Modules) {
    try {
        $report = Get-Content -LiteralPath $ReportPath -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
        if ($report -isnot [Collections.IDictionary] -or $report.SchemaVersion -isnot [long] -or
            $report.SchemaVersion -ne 2 -or
            $report.Trivy.Version -cne '0.77.0' -or $report.ArtifactType -cne 'filesystem' -or
            $report.Results -isnot [array] -or $report.Results.Count -eq 0) {
            throw 'Unexpected report format.'
        }

        $covered = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $findings = foreach ($result in $report.Results) {
            if ($result -isnot [Collections.IDictionary] -or $result.Target -isnot [string] -or
                $result.Class -cne 'config' -or $result.Type -cne $Type -or
                $result.Misconfigurations -isnot [array] -or $result.Misconfigurations.Count -eq 0 -or
                $result.MisconfSummary -isnot [Collections.IDictionary] -or
                $result.MisconfSummary.Successes -isnot [long] -or $result.MisconfSummary.Failures -isnot [long] -or
                $result.MisconfSummary.Successes -ne @($result.Misconfigurations | Where-Object Status -CEQ 'PASS').Count -or
                $result.MisconfSummary.Failures -ne @($result.Misconfigurations | Where-Object Status -CEQ 'FAIL').Count) {
                throw 'Unexpected result format.'
            }
            $target = $result.Target.Replace('\', '/')
            $isModule = $Modules.Contains($target)
            if ((-not $isModule -and -not $Targets.ContainsKey($target)) -or -not $seen.Add($target)) {
                throw 'Unknown or duplicate scan target.'
            }
            foreach ($finding in $result.Misconfigurations) {
                if ($finding -isnot [Collections.IDictionary] -or
                    $finding.ID -isnot [string] -or $finding.ID -cnotmatch '\A[A-Z0-9]+(?:-[A-Z0-9]+)+\z' -or
                    $finding.Status -cnotin @('PASS', 'FAIL') -or
                    $finding.Severity -cnotin @('UNKNOWN', 'LOW', 'MEDIUM', 'HIGH', 'CRITICAL')) {
                    throw 'Unexpected finding format.'
                }
                if ($finding.ID -ceq 'LUNA-COVERAGE-001') {
                    if ($finding.Status -cne 'PASS' -or ($Type -eq 'terraform' -and -not $isModule) -or
                        -not $covered.Add($target)) {
                        throw 'Unexpected coverage check.'
                    }
                }
                elseif ($finding.Status -ceq 'FAIL' -and $finding.Severity -cin @('HIGH', 'CRITICAL')) {
                    [pscustomobject]@{
                        Id = $finding.ID
                        Severity = $finding.Severity
                        Path = $Targets[$target] ?? $target
                        CanSuppress = -not $isModule
                    }
                }
            }
        }
        return @{ Covered = $covered; Findings = @($findings) }
    }
    catch {
        throw "Trivy did not write a valid $Type IaC report."
    }
}

function Invoke-DefinitionScan([string] $Type, [string] $ScanRoot, $Targets) {
    $reportPath = Join-Path $scratch.FullName "$Type.json"
    $logPath = Join-Path $scratch.FullName "$Type.log"
    $filePatterns = @()
    if ($Type -eq 'azure-arm') {
        # This tree contains only ARM inputs. Force the parser to see output-only
        # templates as well; automatic detection does not cover every such file.
        $filePatterns = @('--file-patterns', 'azure-arm:.*\.json$')
    }
    & trivy --debug config --config= --ignorefile= --cache-dir (Join-Path $scratch.FullName 'cache') `
        --disable-telemetry --skip-version-check --skip-check-update --tf-exclude-downloaded-modules `
        --misconfig-scanners $Type @filePatterns --config-check $coveragePolicy --check-namespaces builtin,luna `
        --include-non-failures --severity UNKNOWN,LOW,MEDIUM,HIGH,CRITICAL `
        --format json --output $reportPath -- $ScanRoot *> $logPath
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
        throw 'Trivy could not complete the IaC scan. Check the installed version and local scanner diagnostics.'
    }

    $modules = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $parsedFiles = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $module = $null
    foreach ($line in Get-Content -LiteralPath $logPath) {
        # An empty scratch cache with updates disabled uses the CLI's embedded
        # checks. Other scanner errors may leave a partial report with exit 0.
        if ($line -match '^\S+\s+ERROR\s+' -and
            $line -notmatch '^\S+\s+ERROR\s+\[misconfig\] Falling back to embedded checks\s+err="failed to check cache: cache does not exist at ') {
            throw "Trivy logged an error during the $Type IaC scan."
        }
        if ($Type -ne 'terraform') { continue }

        # Trivy reports a Terraform root module rather than a passing row per
        # file. Count successful parses during module scans, not discovery.
        if ($line -match '^\S+\s+INFO\s+\[terraform scanner\] Scanning root module\s+file_path=(?<path>"(?:[^"\\]|\\.)*")$') {
            $module = (ConvertFrom-Json -InputObject $Matches.path).Replace('\', '/')
            [void] $modules.Add($module)
        }
        elseif ($null -ne $module -and $line -match '^\S+\s+DEBUG\s+\[terraform parser\] Added file\s+.*\bfile_path=(?<path>"(?:[^"\\]|\\.)*")$') {
            $file = (ConvertFrom-Json -InputObject $Matches.path).Replace('\', '/')
            $parsedFiles[$file] = $module
        }
    }

    $scan = Read-ScanReport $reportPath $Type $Targets $modules
    foreach ($target in $Targets.Keys) {
        $coverageTarget = if ($Type -eq 'terraform') { $parsedFiles[$target] } else { $target }
        if (-not $scan.Covered.Contains($coverageTarget)) {
            $label = ConvertTo-Json -Compress -InputObject $Targets[$target]
            throw "Trivy did not confirm $Type scan coverage for $label."
        }
    }
    foreach ($module in $modules) {
        if (-not $scan.Covered.Contains($module)) { throw 'Trivy did not report a scanned Terraform root module.' }
    }
    return $scan.Findings
}

$scratch = $null
try {
    try {
        $suppressions = Read-Suppressions
    }
    catch {
        if ($_.Exception.Message -like '*IaC suppression*') { throw }
        throw 'Could not read the IaC suppressions as a JSON array.'
    }

    $definitions = @()
    foreach ($directory in @([IO.Path]::GetDirectoryName($root), $root)) {
        try {
            $item = Get-Item -LiteralPath $directory -Force
        }
        catch [System.Management.Automation.ItemNotFoundException] {
            continue
        }
        if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The eng and eng/infrastructure folders must be real directories, not links.'
        }
    }
    if (Test-Path -LiteralPath $root -PathType Container) {
        $definitions = @(Get-Definitions $root | Sort-Object FullName)
    }
    if ($definitions.Count -eq 0) {
        Write-Host 'No infrastructure definitions in eng/infrastructure.'
        exit 0
    }
    if (-not (Get-Command trivy -CommandType Application -ErrorAction SilentlyContinue)) {
        throw 'Install Trivy 0.77.0 and put it on PATH.'
    }
    if ($definitions.Extension -contains '.bicep' -and
        -not (Get-Command bicep -CommandType Application -ErrorAction SilentlyContinue)) {
        throw 'Install the standalone Bicep CLI and put it on PATH.'
    }

    $scratch = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "luna-iac-$([guid]::NewGuid())")
    $coveragePolicy = Join-Path $scratch.FullName 'coverage.rego'
    # A passing record from the same scanner and report as the built-in checks
    # proves Trivy evaluated even an empty module or output-only template.
    @'
# METADATA
# title: Scan coverage
# scope: package
# custom:
#   id: LUNA-COVERAGE-001
#   severity: LOW
package luna.coverage

import rego.v1

deny contains "Expected configuration input" if {
    input == null
}
'@ | Set-Content -LiteralPath $coveragePolicy

    $targets = @{
        'terraform' = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        'azure-arm' = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    }
    foreach ($definition in $definitions) {
        $path = [IO.Path]::GetRelativePath($root, $definition.FullName).Replace([IO.Path]::DirectorySeparatorChar, '/')
        $label = ConvertTo-Json -Compress -InputObject $path
        if ($path -notmatch $relativePathPattern -or $path -match '(^|/)\.\.?(/|$)|[\x00-\x1f]') {
            throw "Infrastructure definition has an unsupported path: $label."
        }
        if (Select-String -LiteralPath $definition.FullName -Pattern '(?:trivy|tfsec)\s*:\s*ignore\b' -Quiet) {
            throw "Use the IaC suppression file instead of inline suppressions in $label."
        }

        $isBicep = $definition.Extension -eq '.bicep'
        $type = if ($definition.Extension -eq '.tf' -or $definition.Name -like '*.tf.json') { 'terraform' } else { 'azure-arm' }
        # Put compiled Bicep and hand-written ARM in different directories.
        $target = if ($isBicep) { "compiled/$path.json" } elseif ($type -eq 'azure-arm') { "templates/$path" } else { $path }
        $output = Join-Path $scratch.FullName $type $target
        [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))
        if ($isBicep) {
            & bicep build $definition.FullName --outfile $output *> $null
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $output -PathType Leaf)) {
                throw "Bicep could not compile $label. Run bicep build locally to see its diagnostics."
            }
        }
        else {
            Copy-Item -LiteralPath $definition.FullName -Destination $output
        }
        $targets[$type].Add($target, $path)
    }

    $findings = foreach ($type in @('terraform', 'azure-arm')) {
        if ($targets[$type].Count -gt 0) {
            Invoke-DefinitionScan $type (Join-Path $scratch.FullName $type) $targets[$type]
        }
    }

    $blocked = 0
    foreach ($finding in $findings) {
        $details = [ordered]@{ id = $finding.Id; severity = $finding.Severity; path = $finding.Path }
        $label = ConvertTo-Json -Compress -InputObject $details
        if ($finding.CanSuppress -and $suppressions.Contains("$($finding.Id)|$($finding.Path)")) {
            Write-Host "Suppressed: $label"
        }
        else {
            Write-Host "Finding: $label"
            $blocked++
        }
    }
    Write-Host "Scanned $($definitions.Count) infrastructure definition(s); $blocked blocking finding(s)."
    if ($blocked -gt 0) { exit 1 }
}
catch {
    Write-Host "IaC scan failed: $($_.Exception.Message)"
    exit 2
}
finally {
    if ($scratch) { Remove-Item -LiteralPath $scratch.FullName -Recurse -Force }
}
