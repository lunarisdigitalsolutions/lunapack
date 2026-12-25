param($Context)

# Formats Markdown files with Prettier, then lets markdownlint correct what it
# can correct on its own. The lint task reports what is left.

# The helper functions are the same in every Markdown step script of the
# documentation packs, so that all steps work on the same files.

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

# Returns the Markdown files of the scope: files whose name ends in ".md" in
# lower case, in every folder, also in one whose name starts with a dot, but
# never in a "node_modules" folder. With the "all" scope these are the files
# that Git tracks and the new files that Git does not ignore.
function Get-MarkdownFiles {
    $root = $Context.RepositoryRoot
    $files = $Context.Files
    if ($null -eq $files) {
        $inGit = $false
        if (Get-Command -Name git -CommandType Application -ErrorAction SilentlyContinue) {
            $inside = & git -C $root rev-parse --is-inside-work-tree 2> $null
            $inGit = $LASTEXITCODE -eq 0 -and $inside -eq 'true'
        }
        if ($inGit) {
            # Git prints paths as UTF-8, and "-z" stops it from quoting them.
            $encoding = [Console]::OutputEncoding
            [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
            try {
                $output = & git -C $root ls-files --cached --others --exclude-standard -z
            }
            finally {
                [Console]::OutputEncoding = $encoding
            }
            if ($LASTEXITCODE -ne 0) {
                throw "'git ls-files' failed with exit code $LASTEXITCODE."
            }
            $files = ($output -join "`n") -split "`0"
        }
        else {
            # Without Git: every file below the root.
            $files = Get-ChildItem -LiteralPath $root -Recurse -File -Force |
                ForEach-Object { [System.IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/') }
        }
        $global:LASTEXITCODE = 0
    }
    $set = [System.Collections.Generic.SortedSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($file in $files) {
        # Installed packages are not files of this repository, also when Git
        # does not ignore them.
        if ($file -clike '*.md' -and $file -cnotmatch '(^|/)node_modules/' -and
            (Test-Path -LiteralPath (Join-Path $root $file) -PathType Leaf)) {
            $null = $set.Add($file)
        }
    }
    return @($set)
}

# Splits the paths into groups that each fit on one command line.
function Split-Batch {
    param([string[]] $Paths, [int] $MaximumCount = 100, [int] $MaximumLength = 20000)

    $batches = [System.Collections.Generic.List[string[]]]::new()
    $batch = [System.Collections.Generic.List[string]]::new()
    $length = 0
    foreach ($path in $Paths) {
        if ($batch.Count -gt 0 -and ($batch.Count -ge $MaximumCount -or $length + $path.Length -gt $MaximumLength)) {
            $batches.Add($batch.ToArray())
            $batch.Clear()
            $length = 0
        }
        $batch.Add($path)
        $length += $path.Length + 3
    }
    if ($batch.Count -gt 0) {
        $batches.Add($batch.ToArray())
    }
    return , $batches
}

$markdownlint = Get-NodeTool -Package 'markdownlint-cli' -Command 'markdownlint'
$prettier = Get-NodeTool -Package 'prettier' -Command 'prettier'
$failed = 0

foreach ($batch in (Split-Batch (Get-MarkdownFiles))) {
    & node $prettier '--write' '--log-level' 'warn' '--no-error-on-unmatched-pattern' '--' @batch
    if ($LASTEXITCODE -ne 0) {
        $failed = $LASTEXITCODE
    }
    & node $markdownlint '--fix' '--quiet' '--' @batch
    # markdownlint ends with exit code 1 when it found something that it
    # cannot correct. That is not a failure of the format task.
    if ($LASTEXITCODE -gt 1) {
        $failed = $LASTEXITCODE
    }
}
exit $failed
