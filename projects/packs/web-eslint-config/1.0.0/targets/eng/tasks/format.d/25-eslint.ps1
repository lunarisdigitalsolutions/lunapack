param($Context)

# Lets ESLint correct what it can correct on its own in JavaScript and
# TypeScript files, then formats them with Prettier. The lint task reports
# what is left.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$files = @(Get-WebFiles -Context $Context -Extensions 'js', 'mjs', 'cjs', 'jsx', 'ts', 'tsx', 'mts', 'cts')
$eslint = Invoke-NodeTool -Context $Context -Package 'eslint' -Command 'eslint' -Files $files `
    -Options '--fix', '--quiet', '--no-warn-ignored'
$prettier = Invoke-NodeTool -Context $Context -Package 'prettier' -Command 'prettier' -Files $files `
    -Options '--write', '--log-level', 'warn'
# ESLint ends with exit code 1 when it found something that it cannot correct.
# That is not a failure of the format task.
if ($eslint -gt 1) {
    exit $eslint
}
exit $prettier
