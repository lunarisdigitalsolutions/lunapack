#!/usr/bin/env bash

set -euo pipefail

configuration="Debug"
suites=()

usage() {
	cat <<'EOF'
Usage: bash ./test.sh [unit|int|security ...] [--configuration Debug|Release]
EOF
}

while (($# > 0)); do
	case "$1" in
		--configuration)
			configuration="${2:-}"
			shift 2
			;;
		-h | --help)
			usage
			exit 0
			;;
		unit | int | security)
			suites+=("$1")
			shift
			;;
		*)
			echo "Unknown argument: $1" >&2
			usage >&2
			exit 2
			;;
	esac
done

case "$configuration" in
	Debug | Release) ;;
	*)
		echo "Invalid configuration '$configuration'. Expected Debug or Release." >&2
		exit 2
		;;
esac

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# The locked restore below stays authoritative when PowerShell is unavailable.
if command -v pwsh >/dev/null 2>&1; then
	pwsh -NoLogo -NoProfile -NonInteractive -File "$script_dir/scripts/Test-DotnetSdkAlignment.ps1"
fi

if ((${#suites[@]} == 0)); then
	solution_path="$script_dir/projects/cli/src/Lunapack.slnx"
	dotnet restore "$solution_path" --locked-mode
	exec dotnet test --solution "$solution_path" --configuration "$configuration" --no-restore --max-parallel-test-modules 3
fi

for suite_name in "${suites[@]}"; do
	case "$suite_name" in
		unit) test_project='Lunapack.Cli.UnitTests/Lunapack.Cli.UnitTests.csproj' ;;
		int) test_project='Lunapack.Cli.IntegrationTests/Lunapack.Cli.IntegrationTests.csproj' ;;
		security) test_project='Lunapack.Cli.SecurityTests/Lunapack.Cli.SecurityTests.csproj' ;;
	esac

	project_path="$script_dir/projects/cli/src/$test_project"

	dotnet restore "$project_path" --locked-mode
	dotnet test --project "$project_path" --configuration "$configuration" --no-restore
done
