param($Context)

# Formats HTML files with Prettier.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$files = @(Get-WebFiles -Context $Context -Extensions 'html')
$prettier = Invoke-NodeTool -Context $Context -Package 'prettier' -Command 'prettier' -Files $files `
    -Options '--write', '--log-level', 'warn'
exit $prettier
