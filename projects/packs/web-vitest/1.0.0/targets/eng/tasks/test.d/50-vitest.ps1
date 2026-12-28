param($Context)

# Runs the Vitest tests. The unit tests always run, and the component tests
# when web-component-tests is installed. Set TEST_DATABASE_URL to the address
# of a test database to run the database tests as well, and TEST_LIVE to
# "true" to run the tests that call external services. A tier that is selected
# and has no test file fails.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

# Returns the configuration files of a name, in the order in which Vitest looks
# for them.
function Get-ConfigFile {
    param([string] $Name)

    @('ts', 'mts', 'cts', 'js', 'mjs', 'cjs') |
        ForEach-Object { "$Name.config.$_" } |
        Where-Object { Test-Path -LiteralPath (Join-Path $Context.RepositoryRoot $_) -PathType Leaf }
}

# Vitest reads one configuration file and says nothing about the others.
$own = @(Get-ConfigFile -Name 'vitest')
$vite = @(Get-ConfigFile -Name 'vite')
if ($own.Count -gt 1) {
    $ignored = $own[1..($own.Count - 1)] -join ', '
    Write-Warning "Vitest reads $($own[0]) and ignores $ignored. Keep one file: merge './vitest.base.mjs' and your settings into it, and delete the others."
}
if ($own.Count -gt 0 -and $vite.Count -gt 0 -and
    -not (Select-String -LiteralPath (Join-Path $Context.RepositoryRoot $own[0]) -Pattern 'vite\.config' -Quiet)) {
    Write-Warning "Vitest reads $($own[0]) and ignores $($vite[0]). Import $($vite[0]) in $($own[0]) and merge it, to keep its plugins, aliases, and test settings."
}

$vitest = Get-NodeTool -Context $Context -Package 'vitest' -Command 'vitest'
$selected = @()
if ($env:TEST_DATABASE_URL) {
    $selected += 'database'
}
else {
    Write-Host 'Database tests are skipped: TEST_DATABASE_URL is not set.'
}
if ($env:TEST_LIVE -ceq 'true') {
    $selected += 'live'
}
else {
    Write-Host 'Live tests are skipped: TEST_LIVE is not "true".'
}
# The run below passes when another tier has tests, so each selected tier is
# checked on its own.
foreach ($tier in $selected) {
    $files = & node $vitest list --filesOnly --project $tier
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    if (-not $files) {
        throw "the $tier tests are selected, and there is no file '*.$tier.test.*'."
    }
}
& node $vitest run
exit $LASTEXITCODE
