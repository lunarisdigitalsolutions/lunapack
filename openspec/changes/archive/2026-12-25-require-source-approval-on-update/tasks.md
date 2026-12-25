# Tasks

## 1. Source approval

- [x] 1.1 Require approval in real updates; verify named updates, updates of all
      packs, dependencies, and unchanged versions with process tests.
- [x] 1.2 Report required approval in update previews and `luna outdated`; verify
      that neither asks, records approval, or changes the project.
- [x] 1.3 Verify that policy denies a new source before LunaPack contacts it.

## 2. Documentation and validation

- [x] 2.1 Update the developer documentation and `projects/cli/CHANGELOG.md`.
- [x] 2.2 Run the Release build, all CLI test suites, `npm run lint`, and
      `openspec validate require-source-approval-on-update --strict`.
