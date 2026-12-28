param($Context)

# Checks JavaScript and TypeScript files with ESLint and with Prettier.
# Neither changes a file. A warning fails the step like an error.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$files = @(Get-WebFiles -Context $Context -Extensions 'js', 'mjs', 'cjs', 'jsx', 'ts', 'tsx', 'mts', 'cts')
$eslint = Invoke-NodeTool -Context $Context -Package 'eslint' -Command 'eslint' -Files $files `
    -Options '--max-warnings', '0', '--no-warn-ignored'
$prettier = Invoke-NodeTool -Context $Context -Package 'prettier' -Command 'prettier' -Files $files `
    -Options '--check', '--log-level', 'warn'
exit [Math]::Max($eslint, $prettier)
