param($Context)

# Builds and runs the .NET test projects, one after the other. Set
# TEST_DOTNET_ROLES to run only some roles, for example "unit,architecture",
# and TEST_DOTNET_TIMEOUT to change the limit for one project, such as "30m".

$roles = @('unit', 'architecture', 'integration', 'api')
$selected = @("$env:TEST_DOTNET_ROLES" -split '[,;\s]+' | Where-Object { $_ })
foreach ($role in $selected) {
    if ($role -cnotin $roles) {
        throw "TEST_DOTNET_ROLES has '$role'. The roles are: $($roles -join ', ')."
    }
}

# Git leaves out ignored folders and prints paths as UTF-8.
$encoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
try {
    $files = git -c core.quotepath=off ls-files --cached --others --exclude-standard -- '*.csproj' '*.fsproj' '*.vbproj'
}
finally {
    [Console]::OutputEncoding = $encoding
}
if ($LASTEXITCODE -ne 0) { throw 'Git cannot list the projects. Run the task in a Git repository.' }

$projects = @(
    foreach ($file in $files | Sort-Object -Unique) {
        $name = [System.IO.Path]::GetFileNameWithoutExtension($file)
        if ($name -notmatch 'tests?$' -or -not (Test-Path -LiteralPath $file)) { continue }
        $role = dotnet msbuild $file -getProperty:TestRole
        if ($LASTEXITCODE -ne 0) { throw "Cannot read ${file}: $role" }
        if (-not $role) {
            throw "$file has no test role. Import eng/build/*.props in the Directory.Build.props that applies to it."
        }
        if ($role -eq 'custom') { Write-Host "Not run, because TestRole is custom: $file" }
        elseif ($role -ne 'none') { [pscustomobject]@{ File = $file; Name = $name; Role = $role } }
    }
)
foreach ($role in $selected) {
    if ($role -notin $projects.Role) { throw "TEST_DOTNET_ROLES has '$role', and there is no such test project." }
}
if ($projects.Count -eq 0) {
    Write-Host 'There is no .NET test project.'
    return
}

$results = Join-Path $Context.RepositoryRoot 'artifacts/test-results'
if (Test-Path -LiteralPath $results) { Remove-Item -LiteralPath $results -Recurse -Force }
$failed = @(
    foreach ($project in $projects) {
        # The build explains what is wrong with an ambiguous role.
        if ($selected -and $project.Role -notin $selected -and $project.Role -ne 'ambiguous') { continue }
        dotnet test --project $project.File --results-directory (Join-Path $results $project.Name) --timeout ($env:TEST_DOTNET_TIMEOUT ? $env:TEST_DOTNET_TIMEOUT : '10m') | Out-Host
        if ($LASTEXITCODE -ne 0) { $project.File }
    }
)
if ($failed) { throw "these test projects failed: $($failed -join ', ')" }
