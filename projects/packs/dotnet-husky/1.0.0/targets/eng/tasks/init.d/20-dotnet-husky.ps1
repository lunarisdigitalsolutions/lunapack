param($Context)

$ErrorActionPreference = 'Stop'
if ($env:HUSKY -in '0', 'false') { return }
if (-not (Test-Path .git)) { throw 'Run init at the root of a Git repository.' }

$path = git config --default .git/hooks --get core.hooksPath
if ($LASTEXITCODE -ne 0) { throw 'Cannot read the Git hooks path.' }
$managed = '.husky/dotnet'
if ($path -notin '.git/hooks', $managed) {
    Write-Host 'Keeping the existing Git hook manager. Check that it runs .husky/pre-commit.d steps.'
    return
}
if ($path -eq '.git/hooks' -and (Test-Path .husky/pre-commit)) {
    throw 'A pre-commit hook exists but its manager is not active. Prepare that manager first, then rerun init.'
}
if ($path -eq '.git/hooks') {
    $hooks = git rev-parse --git-path hooks
    if ($LASTEXITCODE -ne 0) { throw 'Cannot locate existing Git hooks.' }
    if ((Test-Path $hooks) -and (Get-ChildItem $hooks -Force -File | Where-Object Name -NotLike '*.sample')) {
        throw 'Integrate existing Git hooks before enabling Husky.'
    }
}
if (-not $IsWindows) {
    chmod +x "$managed/pre-commit"
    if ($LASTEXITCODE -ne 0) { throw 'Cannot enable the pre-commit hook.' }
}
dotnet tool run husky install --dir $managed
if ($LASTEXITCODE -ne 0) { throw 'Husky installation failed.' }
