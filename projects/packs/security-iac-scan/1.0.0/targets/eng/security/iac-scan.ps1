#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../infrastructure'))
$policy = Join-Path $PSScriptRoot 'iac-suppressions.json'

function Read-Suppressions {
    $entries = Get-Content -LiteralPath $policy -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
    if ($entries -isnot [array]) {
        throw 'IaC suppressions must be a JSON array.'
    }
    $active = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($entry in $entries) {
        if ($entry -isnot [Collections.IDictionary] -or
            $entry.id -isnot [string] -or $entry.id -cnotmatch '\A[A-Z0-9]+(?:-[A-Z0-9]+)+\z' -or
            $entry.path -isnot [string] -or $entry.path -notmatch '\A[^/\\:*?|"<>]+(?:/[^/\\:*?|"<>]+)*\z' -or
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
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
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
    if (Test-Path -LiteralPath $root -PathType Container) {
        if ((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'The infrastructure folder must not be a symbolic link.'
        }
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
    $scanRoot = Join-Path $scratch.FullName 'scan'
    $targets = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($definition in $definitions) {
        $path = [IO.Path]::GetRelativePath($root, $definition.FullName).Replace('\', '/')
        $label = ConvertTo-Json -Compress -InputObject $path
        if (Select-String -LiteralPath $definition.FullName -Pattern '(?:trivy|tfsec)\s*:\s*ignore\b' -Quiet) {
            throw "Use the IaC suppression file instead of inline suppressions in $label."
        }

        $target = "definitions/$path"
        if ($definition.Extension -eq '.bicep') {
            $target = "compiled/$path.json"
        }
        $output = Join-Path $scanRoot $target
        [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))
        if ($definition.Extension -eq '.bicep') {
            & bicep build $definition.FullName --outfile $output *> $null
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $output -PathType Leaf)) {
                throw "Bicep could not compile $label. Run bicep build locally to see its diagnostics."
            }
        }
        else {
            Copy-Item -LiteralPath $definition.FullName -Destination $output
        }
        $targets.Add($target, $path)
    }

    $reportPath = Join-Path $scratch.FullName 'report.json'
    & trivy config --config= --ignorefile= --cache-dir (Join-Path $scratch.FullName 'cache') `
        --disable-telemetry --skip-version-check --skip-check-update `
        --misconfig-scanners azure-arm,terraform --tf-exclude-downloaded-modules `
        --severity HIGH,CRITICAL --format json --output $reportPath -- $scanRoot *> $null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
        throw 'Trivy could not complete the IaC scan. Check the installed version and local scanner diagnostics.'
    }
    try {
        $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json -AsHashtable
        if ($report.SchemaVersion -ne 2) { throw 'Unexpected report version.' }
    }
    catch {
        throw 'Trivy did not write a valid IaC report.'
    }

    $blocked = 0
    foreach ($result in $report.Results) {
        $target = ([string] $result.Target).Replace('\', '/')
        $path = $targets[$target]
        foreach ($finding in $result.Misconfigurations) {
            if ($finding.Status -ne 'FAIL' -or $finding.Severity -notin @('HIGH', 'CRITICAL')) { continue }
            $details = [ordered]@{ id = $finding.ID; severity = $finding.Severity; path = $path ?? $target }
            $label = ConvertTo-Json -Compress -InputObject $details
            if ($path -and $suppressions.Contains("$($finding.ID)|$path")) {
                Write-Host "Suppressed: $label"
            }
            else {
                Write-Host "Finding: $label"
                $blocked++
            }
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
