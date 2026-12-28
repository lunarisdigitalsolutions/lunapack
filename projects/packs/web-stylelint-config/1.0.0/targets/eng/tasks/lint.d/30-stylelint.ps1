param($Context)

# Checks CSS and SCSS files with Stylelint and with Prettier. Neither changes
# a file. A warning fails the step like an error.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$files = @(Get-WebFiles -Context $Context -Extensions 'css', 'scss')
$stylelint = Invoke-NodeTool -Context $Context -Package 'stylelint' -Command 'stylelint' -Files $files `
    -Options '--max-warnings', '0', '--allow-empty-input'
$prettier = Invoke-NodeTool -Context $Context -Package 'prettier' -Command 'prettier' -Files $files `
    -Options '--check', '--log-level', 'warn'
exit [Math]::Max($stylelint, $prettier)
