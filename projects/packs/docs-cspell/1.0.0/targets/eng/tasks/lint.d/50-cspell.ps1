param($Context)

# Checks the spelling of Markdown files with cspell. The settings are in
# cspell.json. A word that is right for this repository goes into
# cspell-dictionary.txt.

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

$cspell = Get-NodeTool -Package 'cspell' -Command 'cspell'
$options = @('lint', '--no-progress', '--no-summary', '--no-must-find-files')

if ($null -eq $Context.Files) {
    & node $cspell @options '**/*.md'
    exit $LASTEXITCODE
}

$files = @($Context.Files | Where-Object { $_ -like '*.md' })
if ($files.Count -eq 0) {
    return
}

# cspell reads the paths from standard input. A path on the command line is a
# pattern, and a long list of paths does not fit on one command line.
$files | & node $cspell @options '--file-list' 'stdin'
exit $LASTEXITCODE
