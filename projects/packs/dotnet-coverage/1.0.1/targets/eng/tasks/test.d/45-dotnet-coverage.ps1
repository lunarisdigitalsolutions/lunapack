param($Context)

# Prints the line and branch coverage that the .NET tests wrote. There is no
# limit: a low value never fails the task, and a missing report does.

$results = Join-Path $Context.RepositoryRoot 'artifacts/test-results'
if (-not (Test-Path -LiteralPath $results)) { return }

function Format-Rate([string] $Rate) {
    ([double]::Parse($Rate, [cultureinfo]::InvariantCulture) * 100).ToString('0.0', [cultureinfo]::InvariantCulture) + ' %'
}

$rows = foreach ($folder in Get-ChildItem -LiteralPath $results -Directory) {
    if ($folder.Name -clike '*ArchitectureTests') { continue }
    $reports = @(Get-ChildItem -LiteralPath $folder.FullName -Filter '*.cobertura.xml' -File -Recurse)
    if ($reports.Count -eq 0) { throw "$($folder.Name) wrote no coverage report." }
    foreach ($report in $reports) {
        foreach ($package in ([xml](Get-Content -LiteralPath $report.FullName -Raw)).SelectNodes('/coverage/packages/package')) {
            [pscustomobject]@{
                Tests    = $folder.Name
                Covers   = $package.name
                Lines    = Format-Rate $package.'line-rate'
                Branches = Format-Rate $package.'branch-rate'
            }
        }
    }
}
$rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
