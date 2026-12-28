param($Context)

# Lets Stylelint correct what it can correct on its own in CSS and SCSS files,
# then formats them with Prettier. The lint task reports what is left.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$files = @(Get-WebFiles -Context $Context -Extensions 'css', 'scss')
$stylelint = Invoke-NodeTool -Context $Context -Package 'stylelint' -Command 'stylelint' -Files $files `
    -Options '--fix', '--quiet', '--allow-empty-input'
$prettier = Invoke-NodeTool -Context $Context -Package 'prettier' -Command 'prettier' -Files $files `
    -Options '--write', '--log-level', 'warn'
# Stylelint ends with exit code 2 when it found something that it cannot
# correct. That is not a failure of the format task.
if ($stylelint -notin 0, 2) {
    exit $stylelint
}
exit $prettier
