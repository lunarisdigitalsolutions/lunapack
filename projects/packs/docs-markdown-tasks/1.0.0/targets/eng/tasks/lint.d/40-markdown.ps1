param($Context)

# Checks Markdown files with markdownlint and with Prettier. Neither changes a
# file. The rules are in .markdownlint.json and prettier.config.cjs.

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

$markdownlint = Get-NodeTool -Package 'markdownlint-cli' -Command 'markdownlint'
$prettier = Get-NodeTool -Package 'prettier' -Command 'prettier'
$failed = 0

if ($null -eq $Context.Files) {
    & node $markdownlint '--ignore' 'node_modules' '**/*.md'
    if ($LASTEXITCODE -ne 0) {
        $failed = $LASTEXITCODE
    }
    & node $prettier '--check' '--no-error-on-unmatched-pattern' '**/*.md'
    if ($LASTEXITCODE -ne 0) {
        $failed = $LASTEXITCODE
    }
    exit $failed
}

$files = @($Context.Files | Where-Object { $_ -like '*.md' })
# A long list of paths does not fit on one command line.
for ($first = 0; $first -lt $files.Count; $first += 100) {
    $last = [Math]::Min($first + 99, $files.Count - 1)
    $batch = @($files[$first..$last])
    & node $markdownlint '--' @batch
    if ($LASTEXITCODE -ne 0) {
        $failed = $LASTEXITCODE
    }
    & node $prettier '--check' '--' @batch
    if ($LASTEXITCODE -ne 0) {
        $failed = $LASTEXITCODE
    }
}
exit $failed
