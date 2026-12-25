# Tasks

## 1. Command line validation

- [x] 1.1 Reject unknown options and options used as values on `install`,
      `update`, `uninstall`, `trust pack`, and `trust revoke pack`; verify with a
      test that inspects the complete command tree.
- [x] 1.2 Check every pack reference before processing the first one; verify valid
      and invalid forms with unit tests.
- [x] 1.3 Reject destinations, parameters, skipped variables, and script modes
      that start with a dash; verify the message and the `./` form.

## 2. Links

- [x] 2.1 Reject pack-only options and malformed pack input for links before any
      reference is processed; verify with process tests that the workspace and the
      user profile stay byte-identical.
- [x] 2.2 Ignore well-formed pack input for links; verify link installs and
      updates with option combinations that packs reject.

## 3. Documentation and validation

- [x] 3.1 Correct the `--dry-run` phrase in the main `local-pack-lifecycle`
      specification.
- [x] 3.2 Update `docs/developer/cli/commands.md`,
      `docs/developer/cli/commands/lifecycle.md`,
      `docs/developer/manage-links.md`, and `projects/cli/CHANGELOG.md`.
- [x] 3.3 Run the Release build, all CLI test suites, `npm run lint`, and
      `openspec validate reject-misplaced-lifecycle-options --strict`.
