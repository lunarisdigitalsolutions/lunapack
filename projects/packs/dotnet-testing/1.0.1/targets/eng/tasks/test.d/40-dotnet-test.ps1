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

# PowerShell's native pipeline treats stdout as lines and drops CR from CRLF,
# even inside a NUL-delimited Git path. Decode the stream without line handling.
$git = [System.Diagnostics.ProcessStartInfo]::new('git')
$git.WorkingDirectory = $Context.RepositoryRoot
$git.UseShellExecute = $false
$git.RedirectStandardOutput = $true
foreach ($argument in @('ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', '*.csproj', '*.fsproj', '*.vbproj')) {
    $git.ArgumentList.Add($argument)
}
$process = [System.Diagnostics.Process]::Start($git)
try {
    $encoding = [System.Text.UTF8Encoding]::new($false, $true)
    $reader = [System.IO.StreamReader]::new($process.StandardOutput.BaseStream, $encoding, $false)
    try {
        $output = $reader.ReadToEnd()
    }
    finally {
        $reader.Dispose()
    }
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "'git ls-files' failed with exit code $($process.ExitCode)."
    }
}
finally {
    $process.Dispose()
}
$files = $output.Split([char]0, [System.StringSplitOptions]::RemoveEmptyEntries)
$projects = @(
    foreach ($file in Select-OrdinalUnique $files) {
        # Git uses '/' as the separator; PowerShell also treats a literal '\' as one.
        if ($file.Contains('\')) {
            throw "Rename ${file}: a .NET project path must not contain a literal backslash."
        }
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

$timeout = $env:TEST_DOTNET_TIMEOUT ? $env:TEST_DOTNET_TIMEOUT : '10m'
$failed = @(
    foreach ($project in $projects) {
        if ($selected -and $project.Role -notin $selected) { continue }
        if ($project.Name -match '["\t\r\n]') {
            # The SDK strips these characters from project or generated file names.
            Write-Host "Rename $($project.File): dotnet test needs a project file name without quotes, tabs or line breaks."
            $project.File
            continue
        }
        $options = @('--results-directory', (Join-Path $results $project.Name), '--timeout', $timeout)
        if ($project.File -match '["\t\r\n]') {
            # Keep the directory out of both the MSBuild argument and compiler inputs.
            $folder = [System.IO.Path]::GetDirectoryName($project.File)
            $leaf = [System.IO.Path]::GetFileName($project.File)
            $build = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName()))
            Push-Location -LiteralPath $folder
            try {
                dotnet test --project "./$leaf" --artifacts-path $build.FullName @options | Out-Host
            }
            finally {
                Pop-Location
                Remove-Item -LiteralPath $build.FullName -Recurse -Force
            }
        }
        else {
            dotnet test --project "./$($project.File)" @options | Out-Host
        }
        if ($LASTEXITCODE -ne 0) { $project.File }
    }
)
if ($failed) { throw "these test projects failed: $($failed -join ', ')" }
