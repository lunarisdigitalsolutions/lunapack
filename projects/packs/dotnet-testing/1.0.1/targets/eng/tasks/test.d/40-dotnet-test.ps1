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

$results = Join-Path $Context.RepositoryRoot 'artifacts/test-results'
if (Test-Path -LiteralPath $results) { Remove-Item -LiteralPath $results -Recurse -Force }

# Use the task runner's NUL-delimited Git reader and ordinal path comparison.
$files = Get-GitPaths @('ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', '*.csproj', '*.fsproj', '*.vbproj')
$projects = @(
    foreach ($file in Select-OrdinalUnique $files) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { continue }
        $name = [System.IO.Path]::GetFileNameWithoutExtension($file)
        # MSBuild parses quotes a second time, even inside a single argument.
        $msbuildPath = $file.Replace('"', '\"')
        $output = @(dotnet msbuild "./$msbuildPath" -t:CheckTestRole -getProperty:TestRole 2>&1)
        if ($LASTEXITCODE -ne 0) {
            if ($output -match 'MSB4057:.*CheckTestRole') {
                throw "$file has no test role. Import eng/build/*.props in the Directory.Build.props that applies to it."
            }
            throw "Cannot check ${file}: $output"
        }
        $role = $output[-1]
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

$failed = @(
    foreach ($project in $projects) {
        if ($selected -and $project.Role -notin $selected) { continue }
        dotnet test --project "./$($project.File)" --results-directory (Join-Path $results $project.Name) --timeout ($env:TEST_DOTNET_TIMEOUT ? $env:TEST_DOTNET_TIMEOUT : '10m') | Out-Host
        if ($LASTEXITCODE -ne 0) { $project.File }
    }
)
if ($failed) { throw "these test projects failed: $($failed -join ', ')" }
