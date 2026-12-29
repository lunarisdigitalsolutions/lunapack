# github-ci-web

Runs `Check web project` on every pull request. The workflow lives in
`.github/workflows/ci-web.yml` and takes no pack parameters.

```powershell
luna install github-ci-web@1.0.0
```

## Prepare the project

Commit `package-lock.json` and define `build` and `test:e2e:core` in the
root `package.json`. The [web testing foundation](foundation-web-testing.md)
at tier `core` supplies the browser command and the Chromium setup step.
For an existing foundational install, add [web-playwright](web-playwright.md)
separately. Make sure the build writes to the directory Playwright serves.

## What runs

The Ubuntu job uses Node.js 26 and npm 11.21.3, matching
[web-npm-policy](web-npm-policy.md). It caches npm downloads and runs:

1. `npm ci` to install the locked dependencies.
2. `./init.ps1` with `E2E_INSTALL_DEPS=true` to include Linux browser libraries.
3. `./lint.ps1` and `./test.ps1` for the installed lint and test steps.
4. `npm run build`, then `npm run test:e2e:core` against the built site.

Download `web-browser-reports` from the workflow run for seven days. It
includes available files in `playwright-report/` and `test-results/` even
after a test fails. A cancelled job skips the upload.

## With a .NET repository

This workflow sets up no .NET SDK. In a repository that also has
[`dotnet-repository`](dotnet-repository.md), `./init.ps1` and the other root
tasks run .NET commands. They fail when the runner image has no SDK that
`global.json` accepts. As a workaround, add this step to
`.github/workflows/ci-web.yml` before the step that runs `./init.ps1`:

```yaml
- name: Set up the .NET SDK
  uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0
  with:
    global-json-file: global.json
```

The managed file then counts as locally changed.

## Share the checks

The pack includes [github-format-check](github-format-check.md) and
[github-required-check](github-required-check.md), both at `1.0.0`.
The first supplies [repository-tasks](repository-tasks.md) and runs
`Check formatting` separately. The `Required checks` job looks up workflow
runs, checks and statuses on the pull request head commit. It finds both
jobs without a `needs` list. Require `Required checks` in your branch
ruleset; installation leaves GitHub settings unchanged.

The [starter](starter-repository.md) and
[documentation workflow](github-ci-documentation.md) share those dependencies.
`luna uninstall github-ci-web` removes the web workflow and retains checks
still used by another pack. An existing workflow with different content at
the same path blocks installation.
