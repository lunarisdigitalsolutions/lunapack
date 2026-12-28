#requires -Version 7.0

<#
.SYNOPSIS
  Changes the code of one project and shows which changes its tests notice.

.DESCRIPTION
  Runs Stryker.NET with stryker-config.json. The score is advisory: a change
  that no test notices does not fail the script. A failed build or a failed
  test does. Run it on demand or on a schedule for critical projects, and not
  for every pull request.

.PARAMETER TestProject
  The unit test project.

.PARAMETER Project
  The file name of the project to change, such as Shop.csproj. Needed when the
  test project references more than one project.

.EXAMPLE
  pwsh ./eng/testing/mutation-tests.ps1 tests/Shop.UnitTests/Shop.UnitTests.csproj
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)] [string] $TestProject,
    [string] $Project
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$file = Get-Item -LiteralPath $TestProject
$arguments = @(
    '--config-file', (Join-Path $root 'stryker-config.json')
    '--output', (Join-Path $root "artifacts/mutation/$($file.BaseName)")
    '--skip-version-check'
    # Without it, failing tests can end in a score of 100 % and exit code 0.
    '--break-on-initial-test-failure'
)
if ($Project) { $arguments += '--project', $Project }

Push-Location $file.DirectoryName
try {
    dotnet tool run dotnet-stryker @arguments
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
