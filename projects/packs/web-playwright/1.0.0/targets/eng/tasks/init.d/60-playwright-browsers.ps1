param($Context)

# Downloads the browsers for the end-to-end tests. A pipeline gets only the
# small Chromium that has no window. Set E2E_INSTALL_DEPS to "true" on a Linux
# system that lacks the libraries of the browsers. That needs root rights.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

# Stops with a clear message when the package is missing.
$null = Get-NodeTool -Context $Context -Package '@playwright/test' -Command 'playwright'
$options = @()
if ($env:CI) {
    $options += '--only-shell'
}
if ($env:E2E_INSTALL_DEPS -ceq 'true') {
    $options += '--with-deps'
}
& node eng/testing/check-config.mjs
& node eng/testing/install-browsers.mjs @options
exit $LASTEXITCODE
