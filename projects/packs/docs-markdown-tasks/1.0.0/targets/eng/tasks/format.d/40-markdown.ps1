param($Context)

# Formats Markdown files with Prettier, then lets markdownlint correct what it
# can correct on its own. The lint task reports what is left.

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

# markdownlint ends with exit code 1 when it found something that it cannot
# correct. That is not a failure of the format task.
function Test-Failure {
    param([int] $ExitCode, [switch] $Markdownlint)

    return $ExitCode -ne 0 -and -not ($Markdownlint -and $ExitCode -eq 1)
}

if ($null -eq $Context.Files) {
    & node $prettier '--write' '--log-level' 'warn' '--no-error-on-unmatched-pattern' '**/*.md'
    if (Test-Failure $LASTEXITCODE) {
        $failed = $LASTEXITCODE
    }
    & node $markdownlint '--fix' '--quiet' '--ignore' 'node_modules' '**/*.md'
    if (Test-Failure $LASTEXITCODE -Markdownlint) {
        $failed = $LASTEXITCODE
    }
    exit $failed
}

$files = @($Context.Files | Where-Object { $_ -like '*.md' })
# A long list of paths does not fit on one command line.
for ($first = 0; $first -lt $files.Count; $first += 100) {
    $last = [Math]::Min($first + 99, $files.Count - 1)
    $batch = @($files[$first..$last])
    & node $prettier '--write' '--log-level' 'warn' '--' @batch
    if (Test-Failure $LASTEXITCODE) {
        $failed = $LASTEXITCODE
    }
    & node $markdownlint '--fix' '--quiet' '--' @batch
    if (Test-Failure $LASTEXITCODE -Markdownlint) {
        $failed = $LASTEXITCODE
    }
}
exit $failed
