# starter-repository

Sets up a new repository on GitHub with one command: the repository,
documentation, and security foundations, the checks of every pull request,
the protection of the default branch as a file, dependency updates, and
instructions for coding agents.

```powershell
luna install starter-repository@1.0.0 -p projectName="My project"
```

`projectName` becomes the title of `README.md` and of `AGENTS.md`. The command
asks for nothing else. The install writes files only. It changes no setting on
GitHub, and [After the first push](#after-the-first-push) lists the steps that
are left to you.

The starter is for a repository without content. For a repository that already
has a README, workflows, or a branch protection, install the foundations and
the parts that you need one by one, so that you decide about each of them.

After the install, run these commands from the repository root:

```powershell
npm install
./init.ps1
./lint.ps1
```

`npm install` installs the tools and enables the Git hooks in the clone. Every
developer runs it once after cloning. Then commit the files. Git accepts a
message such as `build: Add the repository starter` and rejects a message such
as `added stuff`.

The checks find known patterns and published advisories. They do not show that
a repository is secure, and they decide nothing for you.

## Requirements

| Requirement | Version          | Needed by                                             |
| ----------- | ---------------- | ----------------------------------------------------- |
| Node.js     | 22.22.1 or later | The tools of the hooks and of the Markdown checks     |
| PowerShell  | 7.4 or later     | The two settings scripts. The other scripts run on 7. |
| Git         | Any              | The hooks and the checks                              |
| GitHub CLI  | Any              | Only `apply-ruleset.ps1` and `sync-labels.ps1`        |
| Network     |                  | `npm install`, and the first run of a downloaded tool |

The secret scan downloads Gitleaks, and the workflow check downloads
actionlint and zizmor, each at a pinned version with a checksum, into the
folder `.tools/`, which Git ignores.

## Tiers

The `tier` parameter selects how much the starter installs. Each tier includes
the tiers before it. The three foundations get the same tier.

| Tier           | Install it                                | The foundations install                   | The starter adds                            |
| -------------- | ----------------------------------------- | ----------------------------------------- | ------------------------------------------- |
| `foundational` | Before the first feature is built         | Their `foundational` tier                 | Every part in the next table without a tier |
| `core`         | Before the first production release       | Their `core` tier                         | `github-license-check-workflow`             |
| `advanced`     | Later, when scale or maturity asks for it | Their `advanced` tier, the same as `core` | `repository-codeowners`                     |

```powershell
luna install starter-repository@1.0.0 -p projectName="My project" -p tier=core -p securityContact=mailto:security@example.com
```

The `core` tier needs `securityContact`, and the `advanced` tier needs
`defaultOwner` in addition. See [Parameters](#parameters).

## What it installs

| Pack                                                                      | Tier           | Adds                                                               |
| ------------------------------------------------------------------------- | -------------- | ------------------------------------------------------------------ |
| [`foundation-repository`](foundation-repository.md)                       | Every tier     | Ignore rules, editor settings, a README, root tasks, and Git hooks |
| [`foundation-documentation`](foundation-documentation.md)                 | Every tier     | A `docs/` structure, decision records, and Markdown checks         |
| [`foundation-security`](foundation-security.md)                           | Every tier     | A secret scan before every commit, and a dependency scan           |
| [`agent-instructions`](agent-instructions.md)                             | `foundational` | `AGENTS.md` with the root tasks, and pointers for two tools        |
| [`agent-mcp-config`](agent-mcp-config.md)                                 | `foundational` | `.mcp.json` with an empty server list                              |
| [`repository-pull-request-template`](repository-pull-request-template.md) | `foundational` | A pull request template                                            |
| [`github-ruleset`](github-ruleset.md)                                     | `foundational` | The protection of the default branch as a file, and a script       |
| [`github-labels`](github-labels.md)                                       | `foundational` | The labels as a file, and a script                                 |
| [`github-required-check`](github-required-check.md)                       | `foundational` | The job `Required checks`, which waits for all other checks        |
| [`github-format-check`](github-format-check.md)                           | `foundational` | A job that fails when the format task would change a file          |
| [`github-workflow-hygiene`](github-workflow-hygiene.md)                   | `foundational` | A job that checks the workflows and the pins of their actions      |
| [`github-gitleaks-workflow`](github-gitleaks-workflow.md)                 | `foundational` | The secret scan for every pull request                             |
| [`github-dependency-scan-workflow`](github-dependency-scan-workflow.md)   | `foundational` | The dependency scan for every pull request and once a day          |
| [`github-dependabot`](github-dependabot.md)                               | `foundational` | `.github/dependabot.yml`, with `updater=dependabot`                |
| [`repository-renovate-config`](repository-renovate-config.md)             | `foundational` | `renovate.json`, with `updater=renovate`                           |
| [`github-license-check-workflow`](github-license-check-workflow.md)       | `core`         | The licence check for every pull request                           |
| [`repository-codeowners`](repository-codeowners.md)                       | `advanced`     | `.github/CODEOWNERS` with a default owner                          |

The pages of the foundations list what each of their tiers installs. The
starter itself writes no file. Every file belongs to one of the packs above,
and the page of that pack describes it.

### Why each part is in its tier

- **`foundational`.** A repository needs these parts before the first pull
  request: a protected default branch with one required check, the checks
  that this check waits for, an update tool, and the rules for coding agents.
  Adding them later means a first cleanup of everything that was merged
  without them.
- **`core`.** The licence check is part of the `core` tier of
  `foundation-security`. Its workflow comes with it.
- **`advanced`.** Code owners pay off when several teams work in one
  repository, and a single team gains little from the file. The pack
  also needs the name of an owner, which a first install does not have to
  know.

### Choices that the starter makes

- **One required check.** The ruleset requires the job `Required checks` of
  `github-required-check`. The starter does not install
  `github-pull-request-gate-workflow`. Install one of the two, not both. The
  earlier gate starts only when a label is added, and the workflow check
  reports a finding in its workflow.
- **Nothing is applied.** `github-ruleset` and `github-labels` install a file
  and a script each. Only you change GitHub, with `-Apply`.
- **Dependabot by default.** The target is GitHub, where Dependabot needs no
  setup. The default ecosystems are `github-actions` and `npm`, because the
  starter installs workflows and a `package.json`. Use one update tool, not
  two.
- **An empty server list.** `.mcp.json` gives the tool servers of the
  repository one reviewed place. The install brings no server.
- **The title of `AGENTS.md`.** The starter passes `projectName` on as the
  title, and turns on the section that names the root tasks.

## Parameters

| Parameter     | Type           | Required | Default                 | Use                                                  |
| ------------- | -------------- | -------- | ----------------------- | ---------------------------------------------------- |
| `projectName` | string         | Yes      | None                    | The title of `README.md` and of `AGENTS.md`          |
| `tier`        | enum           | No       | `foundational`          | `foundational`, `core`, or `advanced`                |
| `updater`     | enum           | No       | `dependabot`            | `dependabot`, `renovate`, or `none`                  |
| `ecosystems`  | list of values | No       | `github-actions`, `npm` | With `updater=dependabot`: also `nuget` and `docker` |

Pass `-p ecosystems=<name>` once for each ecosystem. A value that you pass
replaces the default, so name every ecosystem that you want.

The installed packs keep their own parameters, and you pass them in the same
command. Two of them are required from a higher tier on:

| Parameter                | Pack                    | Tier       | Use                                                            |
| ------------------------ | ----------------------- | ---------- | -------------------------------------------------------------- |
| `securityContact`        | `security-disclosure`   | `core`     | Required. Where to report a vulnerability                      |
| `defaultOwner`           | `repository-codeowners` | `advanced` | Required. The user or team that owns every file                |
| `requiredApprovals`      | `github-ruleset`        | Every tier | `0`, `1`, or `2`. Use `0` when one person works alone          |
| `mergeMethod`            | `github-ruleset`        | Every tier | `squash` or `merge`                                            |
| `requireCodeOwnerReview` | `github-ruleset`        | Every tier | `true` with the `advanced` tier, to require the owner's review |
| `scopes`                 | `repository-commitlint` | Every tier | The scopes that a commit message may have                      |
| `additionalLanguages`    | `docs-cspell`           | Every tier | `de` to check German spelling as well                          |
| `formats`                | `agent-mcp-config`      | Every tier | `vscode` to add `.vscode/mcp.json`                             |
| `securityTxt`            | `security-disclosure`   | `core`     | `true` to add `.well-known/security.txt`                       |

The pages of the packs list the others. Luna accepts a parameter only when a
pack of the selected tier has it. With the default tier, an install that
passes `securityContact` stops and changes nothing:

```text
error: Parameter 'securityContact' is not declared by the resolved pack graph.
```

Without a required parameter, Luna asks for it, and stops in a terminal that
cannot ask.

`repository-commitlint` has a post-install script that installs Commitlint
with npm. Luna asks before it runs the script. Pass `--scripts skip` to
install the files only. `npm install` then installs Commitlint from
`package.json`.

## After the first push

1. Open a first pull request, and wait until the job `Required checks` has
   reported once. A ruleset that requires a check that never reports blocks
   every pull request.
2. Look at the difference between the ruleset file and GitHub, and apply the
   file when the difference is what you want. `-Apply` needs admin rights:

   ```powershell
   ./eng/github/apply-ruleset.ps1
   ./eng/github/apply-ruleset.ps1 -Apply
   ```

3. Do the same for the labels:

   ```powershell
   ./eng/github/sync-labels.ps1
   ./eng/github/sync-labels.ps1 -Apply
   ```

4. Replace the placeholder text: the sections of `README.md`, the project
   rules at the end of `AGENTS.md`, and the pages below `docs/`.
5. With the `core` tier, read `SECURITY.md` and check that every sentence is
   true for your project, and review `eng/security/license-policy.json`.
6. Check the update tool. Dependabot starts when `.github/dependabot.yml` is
   on the default branch. Renovate needs its app or a pipeline that runs it.
   With `updater=none`, decide how the repository gets its updates.
7. Add a server to `.mcp.json` only with an exact version and without a
   secret. See [`agent-mcp-config`](agent-mcp-config.md).
8. With the `advanced` tier, add narrower rules to `.github/CODEOWNERS`.

## What it leaves to the project

The starter leaves out what needs a decision of the project, and what does
not install cleanly next to the other parts yet:

| Topic                    | Pack                                | Why it is not part of the starter                                                           |
| ------------------------ | ----------------------------------- | ------------------------------------------------------------------------------------------- |
| Licence                  | `repository-license-mit`            | Which licence a repository has is a legal decision.                                         |
| Contribution guide       | `repository-contribution-guide`     | It needs the setup and validation commands of the project.                                  |
| Issue forms              | `github-issue-forms`                | They fit only when work is tracked in GitHub issues.                                        |
| Conduct and support      | `github-community-health`           | Version 1.0.0 copies `SECURITY.md`, which `security-disclosure` writes at `core`.           |
| Pull request title check | `github-commitlint-workflow`        | The workflow check of the starter reports findings in its workflow.                         |
| Gate with a label        | `github-pull-request-gate-workflow` | The starter has `github-required-check`. Install one of the two, not both.                  |
| Title check and gate     | `github-pull-request-quality`       | It combines the two packs above.                                                            |
| Open source files        | `github-open-source-baseline`       | It combines the contribution guide, the issue forms, and `github-community-health`.         |
| Build and test           | None                                | The starter knows no technology. Add steps to the root tasks and a workflow that runs them. |

Commit messages are checked on your computer by the Git hook. With the merge
method `squash`, the title of a pull request becomes the commit on the default
branch, and no installed job checks that title. Check it in a review until a
version of `github-commitlint-workflow` without the findings exists. The page
of [`github-workflow-hygiene`](github-workflow-hygiene.md#findings-in-workflows-of-other-packs)
lists the findings.

To add a pack later, install it on its own. A parameter that an installed
pack already has, such as `projectName`, is accepted again for a pack that
is new.

## Move to a higher tier

Luna does not apply a new `tier` value to an installed pack. A second install
with another tier stops and changes nothing:

```text
error: Parameter 'tier' is not declared by the resolved pack graph.
```

To move up, install the packs that the tier adds. From `foundational` to
`core`:

```powershell
luna install repository-blame-ignore@1.0.0 docs-arc42@1.0.0 docs-adr-exception@1.0.0 docs-link-check@1.0.0 security-license-check@1.0.0 github-license-check-workflow@1.0.0
luna install security-disclosure@1.0.0 -p securityContact=mailto:security@example.com
```

Use two commands. Luna checks a parameter against each pack of a command,
and the packs of the first command do not have `securityContact`. From `core`
to `advanced`:

```powershell
luna install repository-codeowners@1.0.0 -p defaultOwner=@example-org/maintainers
```

The section "Security checks" in `README.md` does not get the command of the
licence check this way. Add the line by hand, below the section.

To change the update tool later, install the other pack and delete the file
of the first one, `.github/dependabot.yml` or `renovate.json`, by hand.

## How it shares files

Every file that several packs write is merged, not replaced: `README.md`,
`AGENTS.md`, `.gitignore`, `package.json`, and others receive marked sections
or JSON keys. See [Share files between packs](../../explanation/shared-files.md).

Luna keeps an existing pull request template, `.github/labels.json`,
`.github/dependabot.yml`, `renovate.json`, and the configuration files of the
checks unchanged and reports each as skipped. The install stops without
changing anything when the repository already has one of the workflow files,
scripts, or task scripts with other content:

```text
error: Target '.github/workflows/secret-scan.yml' already exists and is not managed by LunaPack.
```

## Known limits

- **The tier is fixed.** See [Move to a higher tier](#move-to-a-higher-tier).
- **A repository with content.** With an existing `README.md` or `AGENTS.md`
  that has a title, the file gets a second title from `projectName`, and
  `./lint.ps1` reports it. Delete one of the two titles.
- **`.vscode/mcp.json`.** With `formats=vscode`, Git ignores the file,
  because `repository-gitignore` ignores `.vscode/`. The page of
  [`agent-mcp-config`](agent-mcp-config.md) has the line that excepts it.
- **No build and no test.** `./test.ps1` passes because it has no step. The
  job `Required checks` waits for the checks that exist. It does not know
  that a build is missing.
- **Runner minutes.** The job `Required checks` holds a runner while the
  other checks run.
- **npm only.** The dependency scan reads `package-lock.json`. See
  [`foundation-security`](foundation-security.md#known-limits).

Each pack page lists the limits of its part.

## What uninstall leaves

`luna uninstall starter-repository` removes the marked sections and the
copied files of every pack that it installed. It leaves:

- `package.json`, `cspell.json`, and `.mcp.json` with the keys that the packs
  merged into them;
- files that only had a marked section, such as `AGENTS.md`, as empty files;
- `.tools/`, `node_modules/`, and the lock file of your package manager;
- everything that was in the repository before the install;
- every setting on GitHub. Remove the required status check from the ruleset
  first, or no pull request can merge.

Uninstall stops with `Managed target '<path>' has changed` when you edited a
file that Luna created or added a section to. That is the normal case after
some weeks of work, because you are meant to fill in most of these files.
Luna deletes none of your text. The pages of the foundations describe how to
uninstall anyway.
