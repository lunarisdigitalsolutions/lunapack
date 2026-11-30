# Tasks

## 1. Collect complete rollback results

- [x] 1.1 Add an internal rollback report and per-entry failure record with a
      canonical project-relative path and reason; verify a transaction-level test
      observes every failed path without an absolute workspace path.
- [x] 1.2 Isolate created-file removal, snapshot restoration, and
      created-directory removal, then continue each later restore phase after
      expected filesystem failures; verify focused unit tests show later entries
      are restored and all failures are collected.
- [x] 1.3 Report a non-empty created directory that cannot be removed after
      rollback and preserve successful no-op behavior; verify existing complete
      rollback tests still pass and a successful restore report contains no
      failures.

## 2. Preserve and report the primary failure

- [x] 2.1 Format apply-time transaction failures with the original error,
      incomplete-state statement, and all rollback failures; verify
      `PackUpdateTransactionTests` asserts non-success, the original reason, every
      failed project-relative path, and the partial-change warning.
- [x] 2.2 Propagate the rollback report through install/update post-apply
      handling without allowing rollback reporting to replace the lifecycle or
      state-write failure; verify captured CLI output retains the primary error and
      every restore failure for both install and update.
- [x] 2.3 Preserve exit code `1` for incomplete rollback and omit the
      incomplete-state statement when rollback succeeds; verify lifecycle tests
      cover incomplete and complete rollback outcomes.

## 3. Record the lifecycle decision and consumer guidance

- [x] 3.1 Create the next sequential accepted ADR from `template.md`, add it to
      `index.md`, and record the best-effort aggregation decision, scope, and
      exclusions; verify ADR numbering, status, and index entry are valid.
- [x] 3.2 Update `docs/internal/architecture/runtime.md` to distinguish
      complete from incomplete install/update rollback; verify the implemented
      boundary, path/reason reporting, and deferred recovery-copy decision match
      this change.
- [x] 3.3 Update public pack lifecycle guidance to tell consumers how to read an
      incomplete-rollback diagnostic; verify the documented failure text matches
      the CLI behavior and the Docusaurus production build succeeds.
- [x] 3.4 Add an externally observable `Unreleased` CLI changelog entry; verify
      it describes continued restore attempts and actionable partial-change
      reporting without implementation terminology.

## 4. Verify the integrated change

- [x] 4.1 Run the unit test project and verify all rollback scenarios pass with
      `rtk dotnet test --project projects/cli/src/Lunapack.Cli.UnitTests/Lunapack.Cli.UnitTests.csproj --no-restore`.
- [x] 4.2 Build and test the full CLI solution and verify
      `rtk dotnet build projects/cli/src/Lunapack.slnx --configuration Release --no-restore`
      and `rtk dotnet test --solution projects/cli/src/Lunapack.slnx --configuration Release --no-build --no-restore`
      succeed.
- [x] 4.3 Validate the OpenSpec change in strict mode and verify
      `rtk openspec validate report-incomplete-transaction-rollback --strict`
      succeeds with every required artifact complete.

## Workflow follow-up

- Archive this change after implementation and review satisfy the specification.
