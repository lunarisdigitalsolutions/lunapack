# Tasks

## 1. Source approval

- [x] 1.1 Require approval in real updates; verify named updates, updates of all
      packs, dependencies, and unchanged versions with process tests.
- [x] 1.2 Report required approval in update previews and `luna outdated`; verify
      that neither asks, records approval, or changes the project.
- [x] 1.3 Verify that policy denies a new source before LunaPack contacts it.
- [x] 1.4 Verify with recorded Git processes that a real update only resolves the ref
      before approval and that a dry run removes the content it fetched.
- [x] 1.5 Default source, trust, and source-switch confirmations to no; verify Enter
      and an unreadable answer with unit tests.

## 2. Documentation and validation

- [x] 2.1 Update the developer documentation and `projects/cli/CHANGELOG.md`.
- [x] 2.2 Run the Release build, all CLI test suites, `npm run lint`, and
      `openspec validate require-source-approval-on-update --strict`.
