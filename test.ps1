[CmdletBinding()]
param(
	[Parameter(Position = 0)]
	[ValidateSet('unit', 'int', 'security')]
	[string[]]$Suite,

	[ValidateSet('Debug', 'Release')]
	[string]$Configuration = 'Debug'
)

& (Join-Path $PSScriptRoot 'scripts/Test-DotnetSdkAlignment.ps1')
if ($LASTEXITCODE -ne 0) {
	exit $LASTEXITCODE
}

if (-not $PSBoundParameters.ContainsKey('Suite')) {
	$solutionPath = Join-Path $PSScriptRoot 'projects/cli/src/Lunapack.slnx'
	& dotnet restore $solutionPath --locked-mode
	if ($LASTEXITCODE -ne 0) {
		exit $LASTEXITCODE
	}

	& dotnet test --solution $solutionPath --configuration $Configuration --no-restore --max-parallel-test-modules 3
	exit $LASTEXITCODE
}

$testProjects = @{
	unit = 'Lunapack.Cli.UnitTests/Lunapack.Cli.UnitTests.csproj'
	int = 'Lunapack.Cli.IntegrationTests/Lunapack.Cli.IntegrationTests.csproj'
	security = 'Lunapack.Cli.SecurityTests/Lunapack.Cli.SecurityTests.csproj'
}

foreach ($suiteName in $Suite) {
	$projectPath = Join-Path $PSScriptRoot "projects/cli/src/$($testProjects[$suiteName])"

	& dotnet restore $projectPath --locked-mode
	if ($LASTEXITCODE -ne 0) {
		exit $LASTEXITCODE
	}

	& dotnet test --project $projectPath --configuration $Configuration --no-restore
	if ($LASTEXITCODE -ne 0) {
		exit $LASTEXITCODE
	}
}
