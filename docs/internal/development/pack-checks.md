# Maintained pack checks

Six checks protect the maintained packs under `projects/packs`, in addition
to `luna validate`. All are Node.js scripts under `scripts/packs` without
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

## Continuous integration

The `PR: Packs` and `Packs: Validate` workflows run all six checks. The
catalog check is a separate job. The fixture tests, the task script tests, the
foundation commit test, the documentation foundation test, and the security
foundation test run in the `Validate packs` job, after pack validation. The
fixture tests and the three foundation tests use the CLI built from the same
commit.
