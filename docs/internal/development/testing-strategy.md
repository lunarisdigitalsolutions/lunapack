# CLI testing strategy

Use this strategy to select, run, and interpret tests for LunaPack CLI changes.
It protects behavior and state boundaries rather than optimizing for one global
coverage percentage.

## Test project responsibilities

| Project                         | Responsibility                                                       |
| ------------------------------- | -------------------------------------------------------------------- |
| `Lunapack.Cli.UnitTests`        | Domain decisions, parsing, formatting, planning, and isolated I/O    |
| `Lunapack.Cli.IntegrationTests` | Real CLI processes, filesystems, Git repositories, and state changes |
| `Lunapack.Cli.SecurityTests`    | Trust, confinement, injection, resource, and filesystem boundaries   |

Keep a test in the narrowest project that can observe the required behavior.
Use integration tests when process dispatch, exit codes, persisted files, or
real operating-system behavior are part of the contract. Security tests may
exercise unit-sized APIs when the protected boundary is the reason the test
exists.

## Design expectations

- Name tests `Scenario_Condition_ExpectedOutcome`.
- Assert observable results, diagnostics, state, and filesystem effects.
- Pair successful state changes with failure and state-preservation cases.
- Parameterize meaningful partitions such as empty, rooted, escaping,
  separator, enum, Boolean, array, and repeated inputs.
- Use a real filesystem for symlink, permission, process, and Git behavior.
- Avoid timing assertions unless a timeout or resource bound is the contract.
  Measure scaling and timings with the report-only
  [CLI performance benchmarks](performance-benchmarks.md) instead.
- Do not expose production internals, weaken validation, or catch broader
  exceptions to make a test pass.

Every feature adds tests for its successful workflow, parser and validation
boundaries, relevant failure recovery, and repeated execution. Every bug fix
adds a regression test that fails without the fix and protects the reported
behavior.

### Process tests and parallelism

Tests run in parallel unless they share state. Integration tests run one test
for each core, because every test starts CLI and Git processes. Use
`--parallel-constraint-report` to see which constraints leave slots idle before
changing how tests run.

Do not serialize a test only because it uses Git. Give it its own repositories
and workspace. Use `[NotInParallel]` only for state that you can name in a
comment, and use a key when only some tests share that state. Without a key, the
test runs alone. That is right for a test that changes environment variables of
the test process or needs an uncontended startup. The attribute does not prevent
other test projects from running at the same time. Mark a case
`[Category("IsolatedProcess")]` as well when its process timing contract
requires isolation from the other test projects in CI. The CLI build action
lists the projects with these cases so it can schedule them after the
concurrent batch.

A test must not assume that a process starts quickly. When a time limit is the
contract, make sure that the process has started before you judge the result.

### Process test fixtures

- `WorkspaceTemplate` builds a fixture directory once for each test session and
  gives every test its own copy. Use it when several cases need the same state,
  and `ProjectTemplates` for an initialized project with a local source. Keep the
  real commands in a test that verifies those commands.
- A copy never contains a CLI profile. The first command in the copy creates one.
  A template that contains its own path or a link fails with an explanation,
  because its copies would be wrong. Add a source with a relative path.
- `GitProcess` runs Git for fixtures without the configuration of the machine. It
  sets a fixed identity and default branch, and disables hooks, signing,
  credential helpers, and background maintenance. Git processes that the CLI
  starts keep the configuration of the machine, as they do for a user.
- The Git link cache belongs to the user and is shared by all tests. Its entries
  are keyed by repository URL. Tests that search it by commit need a unique
  commit, for example through the commit message.

### Managed and native CLI

Process tests start the managed `luna.dll` next to the tests. Set
`LUNAPACK_TEST_CLI_PATH` to the absolute path of an executable to test that one
instead, for example the native build of `./build.ps1`:

```powershell
./build.ps1
$env:LUNAPACK_TEST_CLI_PATH = "$PWD/publish/luna.exe"
./test.ps1 int
Remove-Item Env:LUNAPACK_TEST_CLI_PATH
```

The end of the test log states which CLI ran. Every process test must pass with
both builds. Trimming can remove code that is only reached by reflection, also in
a dependency that suppresses the warning, so a managed run does not prove that
the released binary works. Mark a test `[Category("NativeBuild")]` when it only
proves something with the native binary.

Give subprocesses an isolated workspace and CLI profile. The integration
harness closes stdin and gives each command one minute to exit and close its
output. If it times out, the test reports the command, PID, and available output
and attempts to stop and reap the process tree before disposing the workspace.
For native hook tests, wait for the fixture to report its child PID before
testing cancellation, and await cleanup even when a readiness check fails.

## Local commands

### Change review checklist

- Write a failing behavioral test first. Reproduce the failure, fix its cause,
  then rerun the focused test and all affected suites.
- Before editing an existing assertion, identify the contract and check the
  specification, CLI help and callers. Preserve what the test protects. Change
  the expected behavior only when evidence shows it was wrong; record that
  evidence in the PR. Never invert an assertion, skip or remove a test to get
  a green run. A missing value alone cannot distinguish a successful lookup
  from a failed operation.
- Inspect uncovered **lines and branches** around changed behavior, especially
  failures and preserved state. Run filesystem and process cases on the actual
  supported hosts; distinguish simulated platform selection from native tests.
- Check robustness and allocation costs on representative inputs. Prefer
  stable runtime and language features when they simplify the code. Group
  files by a responsibility readers can name, rather than a file-count quota.
- When updating .NET, review direct and transitive NuGet advisories, deprecated
  dependencies, and stable updates. Keep test helpers and CLI tools aligned with
  their production packages, regenerate locks, and verify a clean locked restore.
  Change the SDK pin in `global.json` and the lock files in one commit, as
  described in [Build and lock files](build-lock-files.md#update-the-sdk).
  Record allocation and elapsed time separately when reporting performance.
- Lead public guidance with the outcome and simplest working example; put
  options and exceptions below. Run changed commands as written from the
  stated starting directory. Record any prerequisite you could not exercise.

### Run the suites

From the repository root, run `./test.ps1` or `bash ./test.sh` to run Unit,
Integration, and Security concurrently. Name suites to run only those suites,
in the order listed. To reproduce a timing failure locally without other
suites running, select the affected suite explicitly:

```powershell
./test.ps1
./test.ps1 unit
./test.ps1 unit,int
./test.ps1 -Suite int,security -Configuration Release
```

```bash
bash ./test.sh
bash ./test.sh unit
bash ./test.sh unit int
bash ./test.sh int security --configuration Release
```

Restore and validate the strict build first:

```powershell
dotnet restore projects/cli/src/Lunapack.slnx --locked-mode
dotnet build projects/cli/src/Lunapack.slnx --configuration Release --no-restore
dotnet test --solution projects/cli/src/Lunapack.slnx --configuration Release --no-build --no-restore --max-parallel-test-modules 3
```

Collect attributable line and branch coverage from instrumentable Debug
binaries. Generated output belongs under `.test-results/` and is ignored:

```powershell
dotnet test --project projects/cli/src/Lunapack.Cli.UnitTests/Lunapack.Cli.UnitTests.csproj --configuration Debug --no-restore --results-directory .test-results/coverage/unit --coverage --coverage-output unit.cobertura.xml --coverage-output-format cobertura
dotnet test --project projects/cli/src/Lunapack.Cli.IntegrationTests/Lunapack.Cli.IntegrationTests.csproj --configuration Debug --no-restore --results-directory .test-results/coverage/integration --coverage --coverage-output integration.cobertura.xml --coverage-output-format cobertura
dotnet test --project projects/cli/src/Lunapack.Cli.SecurityTests/Lunapack.Cli.SecurityTests.csproj --configuration Debug --no-restore --results-directory .test-results/coverage/security --coverage --coverage-output security.cobertura.xml --coverage-output-format cobertura
```

Run CSharpier, .NET style checks, Markdownlint, and Prettier before review:

```powershell
dotnet csharpier check projects
dotnet format style projects/cli/src/Lunapack.slnx --severity info --verify-no-changes --no-restore
npm run lint
npx prettier --check "**/*.{json,css,scss,html,yml,yaml,md}"
```

## Coverage interpretation

Cobertura root attributes report line and branch rates independently. Treat
both as evidence: line coverage shows executed statements, while branch
coverage shows exercised decisions. Reports use Microsoft Code Coverage's
default instrumentation settings. CI collects coverage on Linux x64 only, so code
that runs only on Windows or macOS appears as uncovered.

Review uncovered code by risk. State mutation, rollback, ownership, path
confinement, trust authorization, process invocation, and external-source
handling should approach complete behavioral coverage. Low-risk data accessors
and defensive branches that cannot be induced safely may remain uncovered when
the reason is recorded. Never raise a percentage with redundant tests or tests
that assert implementation details.

## Continuous integration

The CLI action keeps Release validation separate from Debug instrumentation
([ADR-0061](../architecture/adr/0061-separate-release-builds-from-instrumented-tests.md)).
Linux x64 collects coverage from the Debug build and the managed CLI, and then
runs the `NativeBuild` tests against its published binary. The other platforms
run the Release tests without coverage, and their process tests start the
published binary
([ADR-0131](../architecture/adr/0131-test-the-native-binary-and-collect-coverage-on-one-platform.md)).

Microsoft.Testing.Platform runs up to three test projects concurrently
([ADR-0117](../architecture/adr/0117-isolate-timing-sensitive-cli-tests.md)),
then runs the `IsolatedProcess` cases from Unit and Security sequentially
using the same build. CI keeps each phase's TRX and Cobertura files separate
and applies a 15-minute timeout to each test host. The main batch requires
each host to run at least one test. An isolated batch can report only
platform skips, but a filter that selects no tests still fails the job. The whole
build step has a limit of 40 minutes.

When a test fails, the other projects and phases can still finish. The job
summary shows the runner exit code, test host errors or missing reports, and
collapsible details for failed tests from the available reports. Download the
`test-host-*` artifact for raw TRX and runner diagnostics. CI also keeps it when
the build step times out or the job is canceled. Successful Linux x64 runs include
the combined ReportGenerator coverage report. TUnit supplies Microsoft
code coverage and emits Cobertura reports directly; Coverlet is incompatible
with TUnit's Microsoft.Testing.Platform runner.

A public coverage badge is not published. GitHub Actions artifacts have no
stable public metric endpoint, and LunaPack does not depend on an external
coverage service. Revisit a badge only with an accepted service-governance
decision and a stable public endpoint.
