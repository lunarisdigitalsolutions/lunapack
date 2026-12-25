# Tasks

## 1. Decision

- [x] 1.1 Add ADR-0124, mark ADR-0099 as superseded, and update the ADR index;
      verify Markdown lint passes.

## 2. Shared evaluation

- [x] 2.1 Return recorded and inspected target counts from the managed-target
      scan and evaluate policy and integrity in one strict audit evaluator;
      verify strict text output is unchanged and unit and security tests pass.

## 3. JSON output

- [x] 3.1 Add the strict result type, optional finding fields, mapper, and
      source-generated serialization; verify codes, dispositions, ordering,
      summary, and omitted fields with unit tests.
- [x] 3.2 Accept `--strict --format json`; verify with process tests that stdout
      holds one JSON document and that exit codes match text mode for clean,
      drifted, policy, invalid-state, and fail-fast cases.
- [x] 3.3 Verify that report-only JSON output is unchanged.
- [x] 3.4 Add an Unreleased entry to `projects/cli/CHANGELOG.md`.

## 4. Documentation and validation

- [x] 4.1 Update `docs/developer/cli/commands.md`,
      `docs/developer/cli/commands/audit.md`, and
      `docs/developer/advanced/audit-and-recover.md`; verify examples against
      real output.
- [x] 4.2 Run the Release build, all CLI test suites, `npm run lint`, and
      `openspec validate support-strict-audit-json --strict`.
