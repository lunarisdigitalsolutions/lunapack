param($Context)

# Checks HTML files with html-validate and with Prettier. Neither changes a
# file. The rules are in .htmlvalidate.json. A warning fails the step like an
# error.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$files = @(Get-WebFiles -Context $Context -Extensions 'html')
$html = Invoke-NodeTool -Context $Context -Package 'html-validate' -Command 'html-validate' -Files $files `
    -Options '--max-warnings=0' -NothingToCheck 'No files matching patterns'
$prettier = Invoke-NodeTool -Context $Context -Package 'prettier' -Command 'prettier' -Files $files `
    -Options '--check', '--log-level', 'warn'
exit [Math]::Max($html, $prettier)
