# Maintained pack pages

Each page describes one maintained pack: what it installs, which parameters it
has, how it shares files with other packs, and what uninstall leaves behind.

Use the [website pack catalog](https://lunapack.dev/packs/) to choose a pack
and find install commands and parameters. The [repository catalog][catalog]
lists all maintained packs, including drafts.

## Starters

A starter sets up a new project of one kind with one command. It combines
foundations and single packs, and adds no file of its own.

- [`starter-repository`](starter-repository.md): a new repository on GitHub
  with the three foundations below, the pull request checks, the protection
  of the default branch as a file, dependency updates, and instructions for
  coding agents.
- [`starter-dotnet-library`](starter-dotnet-library.md): a .NET library with
  unit tests, coverage, GitHub checks and an optional NuGet release.

## Adoption

- [`adopt-hygiene`](adopt-hygiene.md): introduce formatting checks, a Husky
  hook, and shared agent guidance in a repository with existing files.

## .NET repositories

- [dotnet-repository](dotnet-repository.md): .NET 10 repository setup.
- [dotnet-library](dotnet-library.md): a packable example library and its unit tests.
- [dotnet-nuget-policy](dotnet-nuget-policy.md): feeds, locks and audit errors.
- [dotnet-banned-apis](dotnet-banned-apis.md): clock access checks for C#.
- [dotnet-tools](dotnet-tools.md): local tools and restore on initialization.
- [dotnet-husky](dotnet-husky.md): Git hooks without npm.

## .NET testing foundation

Install [`foundation-dotnet-testing`](foundation-dotnet-testing.md) to set up
the tests of a .NET repository. Each of the packs below also installs on its
own.

- [`dotnet-testing`](dotnet-testing.md): a role for each test project from its
  name, TUnit, and the `test` step.
- [`dotnet-coverage`](dotnet-coverage.md): line and branch coverage without a
  limit.
- [`dotnet-integration-tests`](dotnet-integration-tests.md): a clean database
  in a container for each test, and a host for API tests.
- [`dotnet-architecture-tests`](dotnet-architecture-tests.md): rules about
  layers and dependencies as tests.
- [`dotnet-mutation-tests`](dotnet-mutation-tests.md): mutation tests on
  demand.

## Repository foundation

Install [`foundation-repository`](foundation-repository.md) to set up a
repository before the first feature. It combines the packs below with packs
for ignore rules, editor settings, and lint-staged. Each of the packs below
also installs on its own.

- [`repository-gitattributes`](repository-gitattributes.md): line endings,
  binary files, and generated lock files.
- [`repository-readme`](repository-readme.md): a README skeleton with purpose,
  build, run, and test.
- [`repository-tasks`](repository-tasks.md): root scripts for init, format,
  lint, test, start, and clean.
- [`husky-commitlint`](husky-commitlint.md): a Git hook that checks every
  commit message.
- [`repository-blame-ignore`](repository-blame-ignore.md): a list of commits
  that `git blame` skips.

## Documentation foundation

Install [`foundation-documentation`](foundation-documentation.md) to set up
the documentation of a repository: a structure, decision records, and checks
for Markdown. Each of the packs below also installs on its own.

- [`docs-structure`](docs-structure.md): a `docs/` skeleton with an index for
  each section, a glossary, and a getting-started page.
- [`docs-adr-index`](docs-adr-index.md): an index for architecture decision
  records.
- [`docs-arc42`](docs-arc42.md): an arc42 architecture skeleton with context
  and container diagrams.
- [`docs-adr-exception`](docs-adr-exception.md): a template and a register for
  exceptions to a rule or a decision.
- [`docs-markdown-tasks`](docs-markdown-tasks.md): markdownlint and Prettier
  for Markdown in the lint and format tasks.
- [`docs-cspell`](docs-cspell.md): a spelling check with a project dictionary.
- [`docs-link-check`](docs-link-check.md): a check of links between Markdown
  files.

## Security foundation

Install [`foundation-security`](foundation-security.md) to set up the security
checks of a repository: a secret scan before every commit and a scan of the
dependencies, and with the `core` tier a licence check and a security policy.
Each of the packs below also installs on its own.

- [`security-secret-scanning-gitleaks`](security-secret-scanning-gitleaks.md):
  a secret scan of the Git history with Gitleaks and a project allow list.
- [`husky-gitleaks`](husky-gitleaks.md): the secret scan before every commit.
- [`security-dependency-scan`](security-dependency-scan.md): a check of npm
  and NuGet dependencies for known vulnerabilities.
- [`security-license-check`](security-license-check.md): a check of dependency
  licences against a policy.
- [`security-disclosure`](security-disclosure.md): a `SECURITY.md` and a
  `security.txt`.

The foundation does not depend on a platform. These packs run its checks in
GitHub Actions, and you install them next to it:

- [`github-gitleaks-workflow`](github-gitleaks-workflow.md): the secret scan
  for every pull request and every push to the default branch.
- [`github-dependency-scan-workflow`](github-dependency-scan-workflow.md): the
  dependency scan for every pull request and once a day.
- [`github-license-check-workflow`](github-license-check-workflow.md): the
  licence check for every pull request.

Additional checks and build evidence install independently:

- [`security-sast`](security-sast.md): CodeQL static analysis on pull requests.
- [`security-container-scan`](security-container-scan.md): scan the final local
  Docker image before publishing.
- [`security-iac-scan`](security-iac-scan.md): scan Terraform, ARM and Bicep
  definitions, with owned and expiring exceptions.
- [`security-sbom-artifact`](security-sbom-artifact.md): retain a CycloneDX
  inventory alongside a build artifact.

## Web quality foundation

Install [`foundation-web-quality`](foundation-web-quality.md) to set up the
checks of a web project in TypeScript or JavaScript: an npm policy, linters,
and the same checks before every commit. Each of the packs below also
installs on its own.

- [`web-npm-policy`](web-npm-policy.md): the Node.js version, exact versions,
  a wait of five days for new releases, and checks of the installed packages.
- [`web-typescript-config`](web-typescript-config.md): strict TypeScript
  options and a type check.
- [`web-eslint-config`](web-eslint-config.md): ESLint for TypeScript or
  JavaScript.
- [`web-stylelint-config`](web-stylelint-config.md): Stylelint for CSS and
  SCSS.
- [`web-html-lint`](web-html-lint.md): html-validate for HTML files.
- [`web-accessibility-lint`](web-accessibility-lint.md): static accessibility
  rules for HTML files.

## Web testing foundation

Install [`foundation-web-testing`](foundation-web-testing.md) to set up the
tests of a web project in TypeScript or JavaScript. Each of the packs below
also installs on its own.

- [`web-vitest`](web-vitest.md): unit tests with Vitest, and database and live
  tests that run only when asked for.
- [`web-component-tests`](web-component-tests.md): component tests with jsdom
  and Testing Library.
- [`web-playwright`](web-playwright.md): end-to-end tests, a smoke test, and
  automated accessibility checks with Playwright.

## GitHub governance and CI

These packs set up how a repository on GitHub is reviewed, merged, and kept
up to date. Each pack installs on its own, and
[`starter-repository`](starter-repository.md) installs them together, with
one of the two update tools, and with the code owners when you name an owner.
None of them changes a setting on GitHub during the install.

Review:

- [`repository-codeowners`](repository-codeowners.md): a `CODEOWNERS` file
  with a default owner for every file.
- [`repository-pull-request-template`](repository-pull-request-template.md): a
  pull request template with a short author checklist.

Settings that live in a file, each with a script that shows the difference to
GitHub and changes GitHub only with `-Apply`:

- [`github-ruleset`](github-ruleset.md): the protection of the default branch
  as a ruleset.
- [`github-labels`](github-labels.md): the labels of the repository.

Dependency updates. Install one of the two, not both:

- [`github-dependabot`](github-dependabot.md): a Dependabot configuration
  with grouped weekly updates and a wait of five days for a new release.
- [`repository-renovate-config`](repository-renovate-config.md): a Renovate
  configuration with the same wait.

Checks for every pull request:

- [`github-ci-documentation`](github-ci-documentation.md): runs the root lint
  task with the project's documentation tools.
- [`github-ci-dotnet`](github-ci-dotnet.md): restores locked packages, builds
  with analyzers, lints and tests a .NET repository, and saves the results.
- [`github-ci-web`](github-ci-web.md): lints, tests and builds the web project
  and saves reports from core browser tests.
- [`github-format-check`](github-format-check.md): fails when the format task
  would change a file.
- [`github-workflow-hygiene`](github-workflow-hygiene.md): checks the
  workflows with actionlint and zizmor, and that every action is pinned to a
  full commit SHA.
- [`github-required-check`](github-required-check.md): one job that waits for
  all other checks, for a ruleset to require.

Releases:

- [`github-publish-nuget`](github-publish-nuget.md): checks a library against
  its latest stable version and publishes to NuGet.org on request.
- [`release-notes`](release-notes.md): drafts release notes from the titles of
  merged pull requests, on request.

Install `github-required-check` or the earlier pack
`github-pull-request-gate-workflow`, not both. Each of the two jobs would
wait for, or fail on, the other. The page of `github-required-check`
[compares them](github-required-check.md#with-github-pull-request-gate-workflow).

## Azure infrastructure

- [`azure-bicep-lint`](azure-bicep-lint.md): the Bicep linter in the root lint
  task, with rules about secrets and locations as errors.

## Coding agents

These packs set up what a coding agent reads from a repository. Each pack
installs on its own, and [`starter-repository`](starter-repository.md)
installs both. They do not depend on one agent or one platform.

- [`agent-instructions`](agent-instructions.md): `AGENTS.md` as the one file
  with instructions, with an import in `CLAUDE.md` and a pointer for GitHub
  Copilot.
- [`agent-mcp-config`](agent-mcp-config.md): a shared list of Model Context
  Protocol servers that starts empty.

## What every page says about uninstall

Luna removes a file or a marked section only while the file still has the
content that Luna wrote. When you edited the file after the install,
`luna uninstall` stops with `Managed target '<path>' has changed` and changes
nothing. This also holds for a file that only received a marked section: a
line that you add outside the section is an edit. See
[Ownership and safety](../../explanation/ownership-and-safety.md) for the
rules. The pack pages name the files where this is likely.

[catalog]: https://github.com/lunarisdigitalsolutions/lunapack/blob/main/CATALOG.md
