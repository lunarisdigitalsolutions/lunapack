# Maintained pack checks

Five checks protect the maintained packs under `projects/packs`, in addition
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

## Continuous integration

The `PR: Packs` and `Packs: Validate` workflows run all five checks. The
catalog check is a separate job. The fixture tests, the task script tests, the
foundation commit test, and the documentation foundation test run in the
`Validate packs` job, after pack validation. The fixture tests and the two
foundation tests use the CLI built from the same commit.
