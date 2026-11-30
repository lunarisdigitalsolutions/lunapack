# Design

## Context

`PackUpdateTransaction` records created files, file snapshots, and created
directories, then restores them in reverse-style cleanup phases. Its restore
method currently writes back to the filesystem without isolating individual
operations, so one expected filesystem exception aborts the remaining work.
The transaction catches apply failures, while `PackLifecycleService` also calls
the same rollback after checkpoint or post-mutation failures. See
`proposal.md` and `specs/local-pack-lifecycle/spec.md` for the behavior
contract.

## Goals / Non-Goals

**Goals:**

- Attempt every restore entry when pack install or update rollback runs.
- Keep rollback outcome data separate from CLI rendering.
- Preserve the primary operation failure and add deterministic, actionable
  incomplete-rollback details.
- Cover apply-time failures and failures after managed-file application through
  the same install/update rollback behavior.

**Non-Goals:**

- Guarantee restoration when the filesystem cannot restore a tracked entry.
- Add persistent recovery copies, retention, or cleanup semantics.
- Change uninstall, managed-file move, or link rollback implementations.
- Change command syntax, schemas, successful operations, or machine-readable
  result shapes.

## Decisions

### Return a structured result from rollback

`PackUpdateTransaction.Rollback.Restore` will return an internal report containing
zero or more failures. Each failure will contain a project-relative slash-only
path and the exception reason. The report will expose completeness as an
explicit state rather than using an exception as control flow.

The rollback tracks the project-relative display path together with the
absolute filesystem path. Relative paths will be derived through
`ProjectPath` at the registration boundary, so a restore failure does not leak
the absolute workspace path or introduce a second path-normalization rule.

**Alternatives considered:** returning an `AggregateException` would still
encourage exception-driven handling and can make the primary failure harder to
preserve. Logging directly from the transaction would mix rollback execution
with presentation and make service-level post-hook reporting inconsistent.

### Isolate each restore entry

Each created-file removal, snapshot restoration, and created-directory removal
will run in its own expected-failure boundary. `IOException` and
`UnauthorizedAccessException` failures, including alias-safety failures surfaced
as `IOException`, will be converted into report entries. After a failure, restore
processing will continue with the next entry and the next cleanup phase.

A tracked created directory that remains non-empty after its child restore
attempts will be reported as incomplete rather than silently treated as clean.
Successful no-op cases, such as a created file that is already absent, will not
produce failures. The change will not catch unrelated programming exceptions
or retry filesystem operations.

**Alternatives considered:** a single outer catch is the current failure.
Retrying a failed entry can hide persistent permission or alias problems, adds
nondeterministic timing, and does not remove the need to report a final
failure.

### Compose the original failure with rollback details at the command boundary

The pack lifecycle layer will own final failure rendering. An apply-time
transaction failure will combine the original apply error with the rollback
report before returning the `ManifestOperationResult`. A post-apply failure will
produce the same combined diagnostic after lifecycle, checkpoint, and final
state handling has selected rollback.

When the report is complete, output remains limited to the original operation
failure. When it is incomplete, output will retain that original failure, emit
one stable plain-language statement that the project may be partially changed,
and list every failed project-relative path with its reason. The command will
continue to return a non-zero exit code in both cases.

Manifest and project-state restoration continue independently as they do
today. Their failures remain explicit diagnostics; this change's structured
entry list is limited to `PackUpdateTransaction` managed-file restore entries.

**Alternatives considered:** replacing the original error with the rollback
exception would remove the causal lifecycle failure. Emitting only individual
rollback errors would hide the overall state and complicate callers and tests.

### Verify every rollback failure mode

Transaction tests will inject restore failures across distinct tracked paths,
verify that later entries are still restored, and assert that every failure is
returned with a project-relative path and reason. Lifecycle tests will cover
install/update apply failures and post-mutation hook failures so the original
error and incomplete-state warning remain in captured CLI output. Existing
complete-rollback tests will assert backward-compatible behavior.

**Alternatives considered:** a single unit test for collection would not verify
error propagation from both transaction ownership paths.

## Risks / Trade-offs

- [Risk] More restore attempts can encounter additional inaccessible paths.
  [Mitigation] isolate each entry, preserve all reasons, and keep path-security
  validation on every mutation.
- [Risk] A restore operation may have changed bytes before its final filesystem
  operation fails. [Mitigation] report it conservatively as unresolved; do not
  claim that rollback completed.
- [Risk] A summary line could be overlooked under verbose logging.
  [Mitigation] emit the incomplete-state statement at error level alongside the
  primary command failure and keep every failed path at that same level.
- [Risk] Scope remains uneven across lifecycle commands.
  [Mitigation] document install/update as the implemented boundary in the
  specification, ADR, developer guidance, and changelog; track other rollback
  paths separately.

## Migration Plan

This is a behavior-only CLI release change. No persisted state, schema, or
configuration migration is required. Ship the implementation with focused
rollback tests, the next sequential accepted ADR, internal runtime guidance,
developer lifecycle guidance, and a consumer-facing `Unreleased` changelog
entry. Reverting the CLI release restores the prior rollback behavior without
requiring project migration.
