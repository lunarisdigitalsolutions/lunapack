param($Context)

# Runs the Vitest tests. The unit tests always run, and the component tests
# when web-component-tests is installed. Set TEST_DATABASE_URL to the address
# of a test database to run the database tests as well, and TEST_LIVE to
# "true" to run the tests that call external services.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$vitest = Get-NodeTool -Context $Context -Package 'vitest' -Command 'vitest'
if (-not $env:TEST_DATABASE_URL) {
    Write-Host 'Database tests are skipped: TEST_DATABASE_URL is not set.'
}
if ($env:TEST_LIVE -cne 'true') {
    Write-Host 'Live tests are skipped: TEST_LIVE is not "true".'
}
& node $vitest run
exit $LASTEXITCODE
