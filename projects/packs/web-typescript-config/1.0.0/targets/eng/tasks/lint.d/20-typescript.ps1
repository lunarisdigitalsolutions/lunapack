param($Context)

# Checks the types with the TypeScript compiler and writes no JavaScript. A
# type error can be in a file that did not change, so the step always checks
# the whole project. It does not run when no TypeScript file is in scope.

. (Join-Path $PSScriptRoot '../lib/web-tools.ps1')

$files = @(Get-WebFiles -Context $Context -Extensions 'ts', 'tsx', 'mts', 'cts')
if ($files.Count -eq 0) {
    return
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
