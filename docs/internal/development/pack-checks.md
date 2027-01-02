# Maintained pack checks

The checks for maintained packs under `projects/packs` supplement
`luna validate`. All are Node.js scripts under `scripts/packs` without
dependencies. The catalog check and the composite fixture tests also run
unchanged in other pack repositories.

## Generated catalog

`CATALOG.md` at the repository root is generated from the pack manifests:

```powershell
node scripts/packs/generate-catalog.mjs          # write CATALOG.md
node scripts/packs/generate-catalog.mjs --check  # fail when it is out of date
node --test scripts/packs/tests/catalog.test.mjs
```

`scripts/packs/catalog.config.json` sets the title, the introduction, the
catalog folder, and the output file. A repository whose packs depend on another
catalog names that catalog in `externalCatalog`; the generator then marks those
dependencies.

## Direct installability

Decide for every new pack whether it is directly installable, with the
[criteria for pack authors](../../developer/packs/reference/manifest.md#decide-whether-a-pack-is-directly-installable).
Installable is the default. The checks below only prove that a hidden pack can
be reached; whether hiding it makes sense is a review question:

- Name the smallest directly installable pack that includes the hidden pack,
  and count what else that pack installs. If a user would not want the rest,
  keep the pack installable.
- Examples that stay hidden: `web-task-helpers` (shared functions),
  `github-publish-changed-packs` (script of the publishing workflows), and
  `lint-staged-json` (one line that `lint-staged-quality` covers).
- Examples that stay installable: `lint-staged-typescript` and
  `lint-staged-csharp`, because the packs that include them add many others.

See [ADR-0137](../architecture/adr/0137-keep-packs-directly-installable-by-default.md).

## Composite fixture tests

`scripts/packs/tests/composites.test.mjs` installs every composite that is
directly installable and not a draft. It uses the Luna CLI that the `LUNA_CLI`
environment variable points to:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/composites.test.mjs
```

Without `LUNA_CLI` the tests are skipped locally. In CI a missing `LUNA_CLI`
fails the run.

Each composite is installed twice:

- **Empty repository:** only `lunapack.yml` exists.
- **Existing repository:** every merge target of the composite and every
  [shared file](#shared-files) it writes already exists, with the content from
  `scripts/packs/tests/fixtures/existing`.

Each test checks that:

- the existing content is still present after the install,
- a second install changes no file,
- the uninstall removes the files that the packs added and restores files that
  only received marker sections,
- no pack remains in `lunapack.yml`.

Scripts and instructions are skipped. Required parameters without a default get
a generated value, or the value from `parameters` in
`scripts/packs/tests/composites.config.json`.

A composite whose parameters select what it installs lists the values to test
under `variants` in `composites.config.json`. Each variant has a `name` and can
set `parameters`, `installs` (files that must exist after the install), and
`omits` (files that the install must not add). The composite is then tested
once for each variant, in both repositories, and not with its default values
alone. A variant without `parameters` tests the default values.

A required parameter is passed only when the pack that declares it takes part
in the install. The test reads reference conditions that compare a parameter
with `==` or `!=`, joined with `&&` or `||`, which is the form of the tier
conditions. A reference with another kind of condition counts as active. A
variant that sets a parameter which no pack of its install declares fails the
test, so a value in the configuration cannot be left out without a word.

A composite that is not directly installable is tested through the composites
that include it. One test fails when a hidden pack cannot be reached from any
directly installable pack. A composite whose graph needs an external Git source
is skipped, because the tests run offline.

### Shared files

`sharedFiles` in `composites.config.json` lists the files that several packs
write to. The existing-repository test creates each of them before the install,
when the composite writes to it. See
[Share files between packs](../../developer/packs/explanation/shared-files.md)
for the pattern that packs follow.

`existingFiles` lists further files for one composite. The
existing-repository test creates each of them from the fixture with the same
path. Use it for a file that the packs keep when it exists, such as
`.github/dependabot.yml`, and for a file next to the ones that they install,
such as another workflow. Do not list a file that a pack copies without
`skip-if-exists`: the install stops on it by design.

### Known failures

When a test finds a defect in a pack, do not weaken the test. Add the composite
and the scenario (`empty` or `existing`) to `knownFailures` in
`composites.config.json`, with two values:

- `reason`: one sentence that names the defect.
- `match`: text that the failure message contains, such as the target path.

The test then runs as a `todo` test: it is reported, but it does not fail the
run. A second test checks that the scenario still fails with the `match` text.
That test fails when the pack is fixed or fails for another reason, so remove
or correct the entry then.

## Task script tests

`scripts/packs/tests/repository-tasks.test.mjs` runs the task scripts of the
`repository-tasks` pack in temporary Git repositories. It checks which files
the `staged` and `changed` scopes select, which step scripts run and in which
order, and which exit code a task returns when a step fails:

```powershell
node --test scripts/packs/tests/repository-tasks.test.mjs
```

The tests need Git and PowerShell 7 (`pwsh`), and they do not need the Luna
CLI. Without `pwsh` they are skipped locally. In CI a missing `pwsh` fails the
run.

The tests also cover an install below the top folder of the Git repository, a
folder without a Git repository, renamed and deleted files, file names that
differ only in case, and a caller that has PowerShell strict mode on.

## Foundation commit test

`scripts/packs/tests/foundation-repository.test.mjs` installs
`foundation-repository` into a new Git repository, runs `npm install`, and
makes real commits. A conventional commit must succeed, a message that is not
a conventional commit must be rejected, and `git add --all` must not stage
`node_modules`:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/foundation-repository.test.mjs
```

The composite fixture tests cannot show this, because they do not install
packages or run Git hooks. The test installs with `--scripts skip`, so the
packages come from `package.json` alone. It downloads them from the npm
registry and takes about half a minute. It has its own file for that reason.
Without `LUNA_CLI` it is skipped locally and fails in CI.

## Documentation foundation test

`scripts/packs/tests/foundation-documentation.test.mjs` installs
`foundation-documentation` with the `core` tier into a new, empty Git
repository with the documented command, runs `npm install`, and runs the root
tasks:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/foundation-documentation.test.mjs
```

- `lint.ps1` must pass on the files that the packs installed. This keeps the
  skeletons free of markdownlint findings, formatting differences, unknown
  words, and broken links.
- A misspelled word, a link to a missing file, a link to a missing heading,
  and a markdownlint finding must each make `lint.ps1` fail.
- Every step must select the same files in every scope: a file in a folder
  whose name starts with a dot is checked with `all` and with `staged`, and a
  file that Git ignores or whose extension is `.MD` is checked with neither.
- `-Scope staged` must ignore a file that is not staged, for linting and for
  formatting.
- `format.ps1` must correct a file that `lint.ps1` reports.

Further cases in the same file:

- **Existing README.** A `README.md` with one line and one line break gets the
  sections directly below that line. The case pins what follows: `lint.ps1`
  fails once, `format.ps1` corrects the file, and uninstall then stops because
  the file changed. Change this case when Luna separates an appended section
  from the existing content.
- **Both foundations, with packages.** One case for each install order installs
  `foundation-repository` and `foundation-documentation`, runs `lint.ps1`, and
  makes real commits. The pre-commit hook must correct a staged Markdown file,
  must stop a commit on a markdownlint finding, and must let a misspelled word
  through, because the hook runs no spelling check. The case also checks that
  Luna refuses `projectName` in the second install.
- **Both foundations, without packages.** One case for each order installs and
  uninstalls both composites.
- **`docs-cspell` alone.** Without a parameter the pack writes only its own
  keys. With `additionalLanguages=de`, English and German text pass, and the
  step also finds its files in a folder that is not a Git repository.
- **Step scripts.** The helper functions that select the files must be the
  same text in all four Markdown step scripts.

The test needs the Luna CLI, PowerShell 7, Git, and the npm registry. It
installs packages five times and takes about six minutes on Windows. Without
`LUNA_CLI` or `pwsh` it is skipped locally and fails in CI.

## Security foundation test

`scripts/packs/tests/foundation-security.test.mjs` installs
`foundation-security` and its packs into new Git repositories and runs what
they install:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/foundation-security.test.mjs
```

- **Secret scan.** The default tier is installed into a repository without a
  `package.json`. A commit with a planted secret must stop at the pre-commit
  hook, the history scan must find the secret after a later commit removed
  it, and an allow list entry must hide it. The planted value is put together
  in the test, so that the test file does not contain it. Further cases check
  the exit code outside a Git repository, a download whose checksum differs,
  and the hook on a computer without PowerShell. A configuration that Gitleaks
  cannot read, a program file that is empty or not a program, and a passed
  `--exit-code` must each give exit code 2 and not a finding.
- **Dependency scan and licence check.** Each script runs against npm lock
  files and a .NET project with packages of high and moderate severity, with
  allowed and not allowed licences, with exceptions, and with a registry that
  does not answer. The cases cover an exception that expired, that has no
  date, that names a CVE number, and that matches no finding; a .NET project
  that hides audit warnings with `NoWarn` and `NuGetAuditSuppress`; a
  `package.json` with dependencies and no npm lock file, with a pnpm or Yarn
  lock file, and as a workspace; a lock file in the format of npm 6; and a
  lock file that npm itself writes for a package with a licence in an older
  form.
- **Three foundations.** All six install orders of `foundation-repository`,
  `foundation-documentation`, and `foundation-security` install and uninstall
  with the `core` tier. One order also installs the Node.js packages, runs
  `lint.ps1`, makes a real commit, and stops a commit with a planted secret.
  That repository starts with a `SECURITY.md` that has a title, and gets the
  policy for a repository without one as a second file, so `lint.ps1` checks
  both shapes of the security policy.
- **Workflows.** Each GitHub workflow pack installs a workflow that is valid
  YAML, has only `contents: read`, passes no expression to a shell command,
  and pins every action to a full commit SHA. When `actionlint` is on the
  `PATH`, or the `ACTIONLINT` environment variable names it, the test runs it
  as well. CI downloads actionlint at a pinned version, compares its SHA-256
  checksum, and sets `ACTIONLINT`. The test fails when that variable names a
  program that does not start.

The advisories and the packages come from
`scripts/packs/tests/fixtures/security/fake-registry.mjs`, which the test
starts on a local port. It answers the advisory request of `npm audit`, and it
is a NuGet feed with four packages. It publishes their advisories twice: as
the vulnerability resource that a restore reads, and in the package metadata
that `dotnet list package --vulnerable` reads. The results therefore do not
change when a real advisory is published. Add a package or an advisory there
when a new case needs one.

The test needs the Luna CLI, PowerShell 7, Git, the .NET SDK, the Gitleaks
release on GitHub, and the npm registry. It downloads Gitleaks twice, installs
Node.js packages twice, and asks the npm registry for one small lock file. It
takes about four and a half minutes on Windows.
Without `LUNA_CLI` or `pwsh` it is skipped locally, and without `dotnet` the
NuGet cases are skipped locally. In CI, each of them missing fails the run.

## GitHub governance test

`scripts/packs/tests/github-governance.test.mjs` installs the nine packs for
GitHub governance and CI and runs what they install:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/github-governance.test.mjs
```

- **Each pack alone.** Each pack installs into an empty folder, installs a
  second time without a change to any file, and uninstalls. A second case
  starts with the files that the pack keeps or merges into, and checks that
  their content stays. A file that only the pack may write must stop the
  install when it is already there.
- **Generated files.** The Dependabot file is installed for every choice of
  ecosystems and checked against the schema of SchemaStore, and the Renovate
  file against the schema of the `renovate` npm package. Both must have the
  wait of five days. The ruleset is installed for each parameter value and
  compared with the documented fields. The labels file must have every label
  that another pack sets. The `CODEOWNERS` section must carry its warning
  about earlier rules as a comment.
- **Titles of update pull requests.** The test builds the titles that
  Dependabot and Renovate write for the installed configurations, and checks
  them with the commit rules that `repository-commitlint` installed. The
  titles come from two small functions in the test that follow the title
  rules of both tools, because neither tool runs in the test. Titles with
  the default settings of each tool must fail.
- **Workflows.** The workflows of the three new workflow packs must use
  `pull_request`, read permissions only, and pinned actions. Workflows of the
  catalog pass actionlint. Both workflows and action manifests pass the pin
  check of `github-workflow-hygiene`. The pin check, actionlint, and zizmor
  must each report a planted problem, and a download whose checksum differs
  must stop the script.
- **Pin check.** One case for each way to write an unpinned action or image
  must fail: flow style, keys in quotes, a value on the next line, a
  container, and a service. Pinned forms, and the same words inside a
  `run: |` block or a comment, must pass.
- **Expected zizmor findings.** zizmor scans every staged workflow and action
  manifest using the configuration of the pack. `knownZizmorFindings` lists
  each finding in a workflow of a pack that was released earlier. The test
  fails on a finding that is not listed, and on a listed finding that is
  gone. Do not add a pack of a new pull request to the list: correct its
  workflow. Remove an entry when a new version of its pack has no finding,
  and remove it from the page of `github-workflow-hygiene` as well. A second
  case takes the entries for `.github/zizmor.yml` from that page and checks
  that they hide exactly the listed findings.
- **Scripts that change GitHub.** `apply-ruleset.ps1` and `sync-labels.ps1`
  run against `scripts/packs/tests/fixtures/github/gh`, a stand-in for the
  GitHub CLI that keeps rulesets and labels in a file and writes down every
  call. Without `-Apply`, a script must make no call that changes something.
  With `-Apply`, it must make exactly the expected calls, and none in a
  second run. A missing sign-in, missing rights, and a file with an error
  must each give exit code 2. The test never calls GitHub with a token. The
  stand-in reads options as `gh` does, so a label whose name starts with `-`
  must arrive as a name.
- **Gate.** The decision of `github-required-check` runs on simulated sets of
  checks and workflow runs, with a clock that the test moves: all passed,
  one failed, one cancelled, skipped checks, no other check, a check that
  never ends, a workflow that starts late, a job that ran again, the same
  job name in two workflows, a check of another tool with the name of the
  gate, and commit statuses. Its requests run on simulated answers of
  GitHub: a used-up rate limit, a `retry-after` header, a missing
  permission, and an error of the server.
- **All together.** The nine packs install together with the three
  foundations at the `core` tier. The workflow check and `lint.ps1` must
  pass. The format check must pass on a formatted repository, fail on a
  committed file that is not formatted, and commit nothing.

The schemas are downloaded at a pinned address and compared with a SHA-256
checksum in the test. `scripts/packs/lib/json-schema-subset.mjs` checks a
value against them. It knows the keywords that the two schemas use, and
stops on a keyword that it does not know.

The test needs the Luna CLI, PowerShell 7, Git, the releases of actionlint and
zizmor on GitHub, the two schema addresses, and the npm registry. It installs
Node.js packages once. The last run took about eleven minutes on Windows,
most of it in the case that installs the Node.js packages. Without
`LUNA_CLI` or `pwsh` the cases that need them are skipped locally and fail in
CI.

## Coding agent test

`scripts/packs/tests/agent-basics.test.mjs` installs `agent-instructions` and
`agent-mcp-config` and checks what they write:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/agent-basics.test.mjs
```

- **ADR-0128 for every release.** One assertion reads every release under
  `projects/packs`. A managed file with the target `AGENTS.md`, `.mcp.json`,
  or `.vscode/mcp.json` must use a merge, and only `agent-instructions` may
  have the target `CLAUDE.md` or `.github/copilot-instructions.md`. A
  managed folder counts with every file in it. A second case gives the same
  check releases that break the rule, so that it cannot pass by reading
  nothing.
- **Each pack alone.** Each pack installs into an empty folder and
  uninstalls. A second install must end with 1 and `already installed`, and
  with a parameter with `is not declared by the resolved pack graph`. The
  test then compares every file, `lunapack.yml`, and the lock file. A second
  case starts with an `AGENTS.md` that has a title and the section of
  another pack, a `CLAUDE.md`, a Copilot file, and two MCP files with a
  server, installs without a parameter, and checks that their content
  stays, that the title stays the only one, and that all comes back after
  the uninstall.
- **The title.** A plain install into an empty folder adds no title and the
  comment for MD041 once. An install with `title` adds exactly one title,
  as the first line, and no comment.
- **Every parameter combination.** `agent-instructions` is installed for
  every choice of `claudeImport`, `copilotPointer`, and `rootTasks`, without
  a title, with a title, and with an empty title. `AGENTS.md` must name the
  task scripts only when the pack installs them. `agent-mcp-config` is
  installed for every choice of `formats`, and each file must be exactly
  the documented root key with an empty list.
- **Rules in one file.** `CLAUDE.md` must add the line `@AGENTS.md` and no
  other text, the Copilot file two lines with a link to `AGENTS.md`, and
  neither may repeat a line of `AGENTS.md`.
- **Documented stops.** An `AGENTS.md` with rules of the project must stop
  the uninstall. An MCP file with a comment, and one with a byte order
  mark, must stop the install. None may change a file. A merge into a file
  that has the key may change only white space.
- **With the three foundations.** Both packs install with the foundations
  at the `core` tier in two orders: before them into an empty repository,
  and after them, without a title parameter, into a repository whose files
  have content and a title. `lint.ps1` must pass on the new files without a
  title, on the files that had content before, and on a new file with a
  title. It must fail on a second title and on a misspelled word in the
  Copilot file. After the uninstall of the two packs, every other file is
  as it was.
- **`.vscode/mcp.json` and `.gitignore`.** In both orders,
  `git check-ignore` must report `.vscode/mcp.json` as ignored and
  `.mcp.json` as not ignored, and the line `!.vscode/mcp.json` at the end
  of `.gitignore` must end that. This pins what the pack page says about
  `repository-gitignore@1.0.0`. Change the case and the page when a new
  version of that pack excepts the file.

No released pack other than `agent-instructions` adds a section to
`AGENTS.md` yet. The loops that install such packs therefore run nothing,
and the section of another pack in the fixture stands in for them. The
first released pack with a section takes part without a change to the test.

The test needs the Luna CLI, PowerShell 7, Git, and the npm registry. It
installs Node.js packages once. A repository without a foundation gets only
the releases that the two packs can reach as its catalog, not all of them.
It takes about half a minute in CI on Linux and one to one and a half
minutes on Windows, where files and processes are slower. Most of it is the
case with the foundations.
Without `LUNA_CLI` it is skipped locally, and without `pwsh` the case with
the foundations is skipped locally. In CI, each of them missing fails the
run.

## Repository starter test

`scripts/packs/tests/starter-repository.test.mjs` is the acceptance test of
`starter-repository`. It installs the starter once into an empty Git
repository and checks that the result works without a further step:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/starter-repository.test.mjs
```

It runs two cases: the default tier with Dependabot and without a code
owner, and the `advanced` tier with Renovate and `defaultOwner`. Each case
checks, in this order:

- **Files.** The files of the tier, the update tool, and the code owner are
  there, and the files of the other tier, the other tool, and the packs that
  the starter leaves out are not. Every JSON and YAML file can be read.
  `.mcp.json` has an empty server list. `README.md` and `AGENTS.md` have the
  project name as their one title, and the README sections are in the order
  of the packs.
- **Instructions.** The install prints the instruction of the starter, and
  not those of the parts that the starter references.
- **Ruleset and gate.** The one required status check in the ruleset file is
  the name of the job in `required-check.yml`. The ruleset requires a review
  by a code owner exactly when the `CODEOWNERS` file is installed.
- **Settings scripts.** `apply-ruleset.ps1` and `sync-labels.ps1` run without
  `-Apply` against the stand-in for the GitHub CLI of the
  [governance test](#github-governance-test). Each must end with 1, report a
  dry run, and make no call that changes something. The ruleset script must
  not warn that no workflow has the required job. The test never passes
  `-Apply`.
- **Packages and Git.** `npm install` works and enables the hooks. After
  `git add --all`, Git ignores only `node_modules/`, `.husky/_/`, and
  `.tools/`, and tracks every installed file and `package-lock.json`.
- **Root tasks.** `init.ps1`, `format.ps1`, `lint.ps1`, and `test.ps1` end
  with 0, and the format task changes no file.
- **Commits.** A commit with a message that is not conventional is rejected.
  A conventional one passes the secret scan, lint-staged, and Commitlint, and
  leaves a clean working folder.
- **Update titles.** The titles that the selected update tool gives its pull
  requests pass the installed commit rules.
- **Workflow steps.** The first commit becomes `origin/main`, and a branch
  adds a second commit, as in a first pull request. The test then reads
  every file in `.github/workflows/` and runs each step that has a command,
  with the shell and the environment of the step: `npm ci`, the format check
  of the changed files, the dependency scan, the secret scan of the history,
  and the workflow check. Each must end with 0. The list comes from the
  installed files, so the test runs the steps of a workflow that a later
  version adds without a change. A step with a condition or a value that the
  test cannot read fails the test. One command is not run and is named in
  `notLocal` with the reason: the script of the gate job, which asks GitHub
  for the checks of a commit. The counts of the workflow check must match
  the installed files.

Two more tests are in the same file:

- **Code owners.** For each tier, an install without `defaultOwner` writes
  no `CODEOWNERS` file and leaves `require_code_owner_review` false, and an
  install with it writes the file and sets the rule to true. An install that
  passes `requireCodeOwnerReview` stops, because the starter sets the value.
- **Licence check.** The starter leaves `github-license-check-workflow` out,
  because the licence check reports three packages of the installed tools.
  The test pins this state. At `core`, `license-check.ps1` must end with 1
  and name exactly the packages in `licenceFindings`. The test then adds the
  exception entries from the JSON block of the pack page, and the script
  must end with 0. Last, it installs the workflow pack and runs the workflow
  steps again. When a new version of a tool changes the list, correct
  `licenceFindings` and the pack page together. When the check passes
  without an exception, a new version of the starter can include the
  workflow.
  The setup of the stand-in is in
  `scripts/packs/tests/support/github-stub.mjs`, which the governance test uses
  as well. The [composite fixture tests](#composite-fixture-tests) cover what
  this test leaves out: the other tiers and update tools, a repository that
  already has the files, the second install, and the uninstall.

A part that makes a check fail here is corrected in the part, with a new
version. The starter adds no file to hide it, and the test gets no list of
accepted findings.

The test needs the Luna CLI, PowerShell 7, Git, the npm registry, and the
releases of Gitleaks, actionlint, and zizmor on GitHub. The first case
downloads the three tools with the scripts of the packs, and the later ones
get a copy. Each case installs its Node.js packages, because the tiers have
different ones. The last run took about five minutes on Windows. Without
`LUNA_CLI` or `pwsh` the cases are skipped locally and fail in CI.

## Web quality foundation test

`scripts/packs/tests/foundation-web-quality.test.mjs` installs
`foundation-web-quality`, runs `npm install`, and runs the root tasks:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/foundation-web-quality.test.mjs
```

The test needs npm 11.16.0 or later, because an older npm ignores two settings
of the web npm policy. `Validate packs` runs it with Node.js 26 and npm
11.21.3, and the other tests with Node.js 22.

- **TypeScript.** The foundation is installed after `starter-repository`.
  `lint.ps1` must pass on the installed files and on a small sample. One
  mistake for each tool must fail the step of that tool: a type error, a rule
  of ESLint with and without types, Stylelint for CSS and SCSS, the HTML
  standard, and accessibility. A `tsconfig.json` without `strict` must give a
  warning, and one that only has references must be followed.
- **JavaScript.** The foundation is installed into an empty repository. The
  lock file must not have `typescript` or `typescript-eslint`. The same
  mistakes must fail, and an ESLint warning must fail as well. The case also
  covers the format task, files that Git or html-validate ignores, real
  commits through the pre-commit hook, and the signature check.
- **Existing files.** The configuration files of a repository must stay, a
  package that both name gets the version of the pack, and uninstall restores
  `.npmrc`.
- **Order of lint-staged tasks.** In both orders with `lint-staged-quality`,
  only one list for each file type may have a tool that writes files.
  lint-staged runs the lists at the same time.

The test does not check the wait of five days, because that needs a package
that was published in the last days. When you raise the npm version of
`web-npm-policy`, install such a package by hand and expect `ETARGET`.

The test needs the Luna CLI, PowerShell 7, Git, and the npm registry. It
installs Node.js packages twice and takes about four minutes on Windows.
Without `LUNA_CLI` or `pwsh` it is skipped locally and fails in CI.

## Web testing foundation test

`scripts/packs/tests/foundation-web-testing.test.mjs` installs
`foundation-web-testing`, runs `npm install`, and runs the tests that the packs
add:

```powershell
$env:LUNA_CLI = 'C:\path\to\luna.exe'
node --test scripts/packs/tests/foundation-web-testing.test.mjs
```

- **TypeScript, `core` tier.** The foundation is installed after
  `starter-repository` and `foundation-web-quality`. `lint.ps1` must pass on
  the installed files and on tests in TypeScript. A failing unit or component
  test must fail `test.ps1`. A configuration in TypeScript that imports a base
  must pass the lint task, a second configuration file must give a warning, and
  an end-to-end run without a matching test must fail. The tests run against a
  small page: the
  axe check must fail on an image without a text alternative, and the smoke
  test on a script that is missing in the build.
- **JavaScript, default tier.** The foundation is installed into an empty
  repository. The database and live tiers must be skipped by default, run with
  their setting, and fail when asked for without it. A local server stands in
  for the database and the service. A selected tier without a test file, the
  live sample without its address, a live run on a pull request, and a project
  without a test must fail.
- **Without packages.** The static server must not serve a file outside of its
  folder, the environment must select the server, and the page must name every
  key that uninstall leaves.

The test needs the Luna CLI, PowerShell 7, Git, the npm registry, and the
download server of Playwright. It installs Node.js packages twice, downloads
the headless Chromium once, and takes about two minutes on Windows. Port 4173
must be free. Without `LUNA_CLI` or `pwsh` it is skipped locally and fails in
CI.

## .NET library and testing packs

Set `LUNA_CLI` to the locally published executable. Use the SDK selected by
the .NET repository pack, Git, PowerShell 7.4 or later and access to NuGet.
Run the relevant suites under `scripts/packs/tests/` with `node --test`:

- `foundation-dotnet-testing.test.mjs` verifies the role checks, updates,
  package versions, root SDK items, helper compilation, coverage and mutation
  tests. The Linux path case needs a case-sensitive filesystem. The database
  cases need Linux containers. A second rent during async disposal must get
  a different database for both base classes.
- `github-ci-dotnet.test.mjs` checks the pull request commands, including the
  independent cleanup of earlier test reports by the workflow and the task.
- `dotnet-library.test.mjs` builds the solution, runs its tests and exercises
  the real Husky hook on incorrectly formatted C#.
- `github-publish-nuget.test.mjs` runs the unprivileged job, consumes a local
  package and checks API compatibility against a local baseline with simulated
  registry responses. The fixture with the web testing foundation also needs
  npm 11.21.3 or later and downloads headless Chromium. The publishing job is
  inspected only.
- `starter-dotnet-library.test.mjs` exercises the starter alone and next to
  the repository starter and an existing testing foundation. It also needs npm
  and downloads actionlint and zizmor. It never changes GitHub settings.

## Security scan and SBOM packs

Run `node --test scripts/packs/tests/security-scans.test.mjs` with `LUNA_CLI`
and PowerShell 7. Set `ACTIONLINT` to the actionlint executable to check the
installed workflows, a configured CodeQL matrix, and the documented consumer
build workflow. The consumer example uses the actions from the installed packs
and checks the image gate and SBOM wiring without pushing an image.

The IaC cases use scanner stubs to verify the exit contract, report shape,
coverage records, and exact exceptions. When changing the Trivy pin or coverage
logic, also run the installed script with real pinned Trivy and Bicep against
clean Terraform (including a local module and `.tf.json`), ARM, and output-only
Bicep files. Trivy 0.77.0 reports successful Terraform parses in its debug log
and scans by root module; ARM coverage is reported per input template.

## Continuous integration

The `PR: Packs` and `Packs: Validate` workflows run the catalog check as a
separate job. The [validation action](../../../.github/actions/packs/validate/action.yml)
lists the suites and prerequisites in execution order. Install tests use
the CLI built from the same commit.
