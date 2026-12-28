# Functions that the lint and format steps of the web packs share. A step
# loads this file with ". <path>". It runs nothing on its own.

# Returns the script that starts a command of an installed Node.js package.
function Get-NodeTool {
    param($Context, [string] $Package, [string] $Command)

    $folder = Join-Path $Context.RepositoryRoot "node_modules/$Package"
    $manifest = Join-Path $folder 'package.json'
    if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
        throw "the package '$Package' is not installed. Run 'npm install'."
    }
    $bin = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).bin
    if ($bin -isnot [string]) {
        $bin = $bin.$Command
    }
    return Join-Path $folder $bin
}

# Returns the files of the scope with one of the extensions, which are written
# without a dot. The case of an extension does not matter. With the "all" scope these are the files
# that Git tracks and the new files that Git does not ignore. A file in a
# "node_modules" folder is never returned.
function Get-WebFiles {
    param($Context, [string[]] $Extensions)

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
    $pattern = '\.(' + ($Extensions -join '|') + ')$'
    $set = [System.Collections.Generic.SortedSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($file in $files) {
        if ($file -match $pattern -and $file -cnotmatch '(^|/)node_modules/' -and
            (Test-Path -LiteralPath (Join-Path $root $file) -PathType Leaf)) {
            $null = $set.Add($file)
        }
    }
    return @($set)
}

# Runs a command of a Node.js package on the files, in groups that each fit on
# one command line. Without files it runs nothing, also when the package is not
# installed. Returns 0, or the last exit code that was not 0. A failure
# whose output has the text of NothingToCheck does not count: some tools end
# with an error when their own ignore file excludes every file.
function Invoke-NodeTool {
    param(
        $Context,
        [string] $Package,
        [string] $Command,
        [string[]] $Options,
        [string[]] $Files,
        [string] $NothingToCheck
    )

    if ($Files.Count -eq 0) {
        return 0
    }
    $tool = Get-NodeTool -Context $Context -Package $Package -Command $Command
    $failed = 0
    $index = 0
    while ($index -lt $Files.Count) {
        $batch = [System.Collections.Generic.List[string]]::new()
        $length = 0
        while ($index -lt $Files.Count -and
            ($batch.Count -eq 0 -or $length + $Files[$index].Length -lt 20000)) {
            # "./" keeps a name that starts with "-" from being an option.
            $batch.Add("./$($Files[$index])")
            $length += $Files[$index].Length + 5
            $index++
        }
        & node $tool @Options @batch 2>&1 | ForEach-Object { "$_" } | Tee-Object -Variable output | Out-Host
        if ($LASTEXITCODE -ne 0 -and
            -not ($NothingToCheck -and "$output".Contains($NothingToCheck))) {
            $failed = $LASTEXITCODE
        }
    }
    $global:LASTEXITCODE = 0
    return $failed
}
