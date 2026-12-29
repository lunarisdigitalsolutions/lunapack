param($Context)

# Runs the Bicep linter on eng/infrastructure. The rules are in the
# bicepconfig.json of that folder. A warning is printed and does not fail.

$folder = 'eng/infrastructure'

# A change to a module or to the rules can break another file, so one file in
# the scope is enough to lint all of them.
# The files of a scope leave out deleted files. Git names the staged ones. The
# base of the "changed" scope is not known here, so that scope always lints.
if ($Context.Scope -eq 'staged' -and -not ($Context.Files -clike "$folder/*")) {
    $deleted = @(git -c core.quotepath=off diff --cached --name-only --relative --no-renames --diff-filter=D)
    if ($LASTEXITCODE -ne 0) { throw "'git diff' failed with exit code $LASTEXITCODE." }
    if (-not ($deleted -clike "$folder/*")) { return }
}

$files = @(
    Get-ChildItem -LiteralPath $folder -File -Recurse -Force -ErrorAction Ignore |
        Where-Object Extension -EQ '.bicep' |
        ForEach-Object { [System.IO.Path]::GetRelativePath($Context.RepositoryRoot, $_.FullName).Replace('\', '/') } |
        # Caches of tools and modules hold files that are not yours.
        Where-Object { $_ -notmatch '/(\.bicep|\.git|\.terraform|node_modules)/' } |
        Sort-Object
)
if ($files.Count -eq 0) {
    Write-Host "There is no Bicep file in $folder."
    return
}

$standalone = [bool] (Get-Command bicep -ErrorAction Ignore)
if (-not $standalone) {
    # "az bicep lint" would install Bicep on its own. "version" does not.
    $installed = $false
    if (Get-Command az -ErrorAction Ignore) {
        az bicep version *> $null
        $installed = $LASTEXITCODE -eq 0
    }
    if (-not $installed) {
        throw "$($files.Count) Bicep file(s) cannot be checked, because the Bicep CLI is missing. Install it from https://aka.ms/bicep-install, or run 'az bicep install'."
    }
}

$failed = @(
    foreach ($file in $files) {
        if ($standalone) { bicep lint $file | Out-Host }
        else { az bicep lint --file $file | Out-Host }
        if ($LASTEXITCODE -ne 0) { $file }
    }
)
if ($failed) { throw "these Bicep files have errors: $($failed -join ', ')" }
