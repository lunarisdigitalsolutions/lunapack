# Tasks

## 1. Decision

- [x] 1.1 Add ADR-0130 and update the ADR index; verify Markdown lint passes.

## 2. Uninstall preview

- [x] 2.1 Extract the removal plan from the uninstall path and add
      `luna uninstall --dry-run`; verify that existing uninstall tests pass
      unchanged, that a preview runs no hook and changes no file, and that a link
      is rejected.

## 3. Plan content

- [x] 3.1 Record local modifications and relocated targets in planned actions and
      share the hook disposition between formats; verify with unit tests and
      unchanged text output.
- [x] 3.2 Classify rejections with typed results; verify each class with unit
      tests and unchanged error messages.

## 4. JSON output

- [x] 4.1 Add the plan result type, mapper, and source-generated serialization;
      verify ordering, enum values, outcomes, and findings with unit tests.
- [x] 4.2 Accept `--format json` with `--dry-run`; verify checked-in documents,
      one document on stdout, equal exit codes in both formats, an unchanged
      workspace, and that no location, value, or hook command is printed.
- [x] 4.3 Compare the files, packs, and sources of each plan with the result of the
      real command, and the message of each rejected plan with its error.

- [x] 4.4 Name the pack and both sources of a source switch, the pack that stays as
      a dependency, and a state that cannot be saved; verify each with a checked-in
      document and the real command.

## 5. Documentation and validation

- [x] 5.1 Update the command reference, the lifecycle guide, the automation guide,
      and the CLI changelog; verify examples against real output.
- [x] 5.2 Run the Release build, all CLI test suites, `npm run lint`, a Native AOT
      publish, and `openspec validate emit-lifecycle-dry-run-plans --strict`.
