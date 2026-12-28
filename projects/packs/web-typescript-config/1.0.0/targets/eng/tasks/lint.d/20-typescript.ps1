param($Context)

# Checks the types with the TypeScript compiler and writes no JavaScript. A
# type error can be in a file that did not change, so the step always checks
# the whole project. It does not run when no TypeScript file is in scope and
# none was deleted, or when the project has no TypeScript file.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$extensions = 'ts', 'tsx', 'mts', 'cts'
$files = @(Get-WebFiles -Context $Context -Extensions $extensions)
if ($files.Count -eq 0) {
    if ($Context.Scope -eq 'all') {
        return
    }
    # The files of a scope leave out deleted files. Git names the staged ones.
    # The base of the "changed" scope is not known here, so that scope checks.
    if ($Context.Scope -eq 'staged') {
        $deleted = @(& git diff --cached --name-only --relative --no-renames --diff-filter=D)
        if ($LASTEXITCODE -ne 0) {
            throw "'git diff' failed with exit code $LASTEXITCODE."
        }
        if (-not ($deleted -match "\.($($extensions -join '|'))$")) {
            return
        }
    }
    $project = [pscustomobject]@{ RepositoryRoot = $Context.RepositoryRoot; Files = $null }
    if (@(Get-WebFiles -Context $project -Extensions $extensions).Count -eq 0) {
        return
    }
}
if (-not (Test-Path -LiteralPath 'tsconfig.json' -PathType Leaf)) {
    throw 'there are TypeScript files and no tsconfig.json.'
}
$tsc = Get-NodeTool -Context $Context -Package 'typescript' -Command 'tsc'

$output = @(& node $tsc '--showConfig' '--project' 'tsconfig.json')
if ($LASTEXITCODE -ne 0) {
    $output | Out-Host
    exit $LASTEXITCODE
}
$config = $output -join "`n" | ConvertFrom-Json -AsHashtable

# A project of references has its files in other tsconfig files. Only the build
# mode of the compiler follows them.
if ($config['references']) {
    & node $tsc '--build' '--noEmit'
    exit $LASTEXITCODE
}
if (-not ($config['compilerOptions'] -and $config['compilerOptions']['strict'])) {
    Write-Host 'warning: tsconfig.json does not set "strict". Let it extend "./tsconfig.base.json".'
}
& node $tsc '--noEmit' '--project' 'tsconfig.json'
exit $LASTEXITCODE
