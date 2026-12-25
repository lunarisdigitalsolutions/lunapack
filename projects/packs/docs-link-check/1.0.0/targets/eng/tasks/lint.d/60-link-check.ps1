param($Context)

# Checks the links in Markdown files with remark. A link to another file must
# point to a file that exists, and a link to a heading must point to a heading
# that exists. The settings are in .remarkrc.json.
#
# Links to other sites are not checked, because such a check is slow and fails
# when the other site is down. Set the environment variable
# LINK_CHECK_EXTERNAL to "true" to check them as well.

function Get-NodeTool {
    param([string] $Package, [string] $Command)

    $folder = Join-Path $Context.RepositoryRoot "node_modules/$Package"
    $manifest = Join-Path $folder 'package.json'
    if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
        throw "the package '$Package' is not installed. Run the install command of your Node package manager, such as 'npm install'."
    }
    $bin = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).bin
    if ($bin -isnot [string]) {
        $bin = $bin.$Command
    }
    return Join-Path $folder $bin
}

$remark = Get-NodeTool -Package 'remark-cli' -Command 'remark'
$options = @('--frail', '--quiet', '--no-stdout', '--silently-ignore')
if ($env:LINK_CHECK_EXTERNAL -eq 'true') {
    $options += @('--use', 'remark-lint-no-dead-urls')
}

if ($null -eq $Context.Files) {
    & node $remark @options '--ext' 'md' '.'
    exit $LASTEXITCODE
}

$files = @($Context.Files | Where-Object { $_ -like '*.md' })
$failed = 0
# A long list of paths does not fit on one command line.
for ($first = 0; $first -lt $files.Count; $first += 100) {
    $last = [Math]::Min($first + 99, $files.Count - 1)
    $batch = @($files[$first..$last])
    & node $remark @options '--' @batch
    if ($LASTEXITCODE -ne 0) {
        $failed = $LASTEXITCODE
    }
}
exit $failed
