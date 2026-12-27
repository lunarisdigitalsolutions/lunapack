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
[A repository with content](#known-limits) lists what the starter does to
files that exist.

After the install, run these commands from the repository root:

```powershell
npm install
./init.ps1
./lint.ps1
```

`npm install` installs the tools, enables the Git hooks in the clone, and
writes `package-lock.json`. Every developer runs it once after cloning. Then
commit `package-lock.json` together with the other files. Dependabot, the
format check, and the dependency scan read the lock file, and `npm ci` in the
format check fails without it. Git accepts a message such as
`build: Add the repository starter` and rejects a message such as
`added stuff`.

The ruleset file requires one approval, by someone other than the person who
pushed last. When you work alone, nobody can give it. Install with
`requiredApprovals=0`, and the file requires a pull request and the passing
check, and no approval:

```powershell
luna install starter-repository@1.0.0 -p projectName="My project" -p requiredApprovals=0
```

The install prints the notes of the parts inside the foundations first, and
the list of the starter last. Follow the last list. It is the same as on this
page.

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

| Tier           | Install it                                | The foundations install                   | The starter adds             |
| -------------- | ----------------------------------------- | ----------------------------------------- | ---------------------------- |
| `foundational` | Before the first feature is built         | Their `foundational` tier                 | Every part in the next table |
| `core`         | Before the first production release       | Their `core` tier                         | Nothing in version 1.0.0     |
| `advanced`     | Later, when scale or maturity asks for it | Their `advanced` tier, the same as `core` | Nothing in version 1.0.0     |

```powershell
luna install starter-repository@1.0.0 -p projectName="My project" -p tier=core -p securityContact=mailto:security@example.com
```

The `core` and `advanced` tiers need `securityContact`. See
[Parameters](#parameters).

At `core`, `foundation-security` installs the licence check as a script, and
no workflow runs it. The script reports three packages of the installed tools
until you record them. See [Turn on the licence check](#turn-on-the-licence-check).

## Code owners

Code owners do not depend on the tier. Pass `defaultOwner` at any tier when
several teams work in the repository, or when changes to the configuration of
coding agents need a named reviewer:

```powershell
luna install starter-repository@1.0.0 -p projectName="My project" -p defaultOwner=@example-org/maintainers
```

With `defaultOwner`, the starter installs
[`repository-codeowners`](repository-codeowners.md), which writes
`.github/CODEOWNERS` with the owner for every file, and the ruleset file gets
`"require_code_owner_review": true`. Without it, the starter installs no
`CODEOWNERS` file and the ruleset requires no review by a code owner. Then
`AGENTS.md`, `.mcp.json`, and every other file have no named reviewer, and
any person who may approve a pull request can approve a change to them.

The starter sets `requireCodeOwnerReview` of `github-ruleset` itself, so the
install does not accept it as a parameter:

```text
error: Parameter 'requireCodeOwnerReview' is fixed by a composite pack.
```

To add code owners after the install, install the pack and change the ruleset
file by hand:

```powershell
luna install repository-codeowners@1.0.0 -p defaultOwner=@example-org/maintainers
```

Then set `"require_code_owner_review": true` in
`.github/rulesets/default-branch.json`, look at the dry run of
`./eng/github/apply-ruleset.ps1`, and apply the file. Without this second
step, GitHub asks the owner for a review and does not wait for it.

## What it installs

| Pack                                                                      | Installed                 | Adds                                                               |
| ------------------------------------------------------------------------- | ------------------------- | ------------------------------------------------------------------ |
| [`foundation-repository`](foundation-repository.md)                       | Every tier, with its tier | Ignore rules, editor settings, a README, root tasks, and Git hooks |
| [`foundation-documentation`](foundation-documentation.md)                 | Every tier, with its tier | A `docs/` structure, decision records, and Markdown checks         |
| [`foundation-security`](foundation-security.md)                           | Every tier, with its tier | A secret scan before every commit, and a dependency scan           |
| [`agent-instructions`](agent-instructions.md)                             | Every tier                | `AGENTS.md` with the root tasks, and pointers for two tools        |
| [`agent-mcp-config`](agent-mcp-config.md)                                 | Every tier                | `.mcp.json` with an empty server list                              |
| [`repository-pull-request-template`](repository-pull-request-template.md) | Every tier                | A pull request template                                            |
| [`github-ruleset`](github-ruleset.md)                                     | Every tier                | The protection of the default branch as a file, and a script       |
| [`github-labels`](github-labels.md)                                       | Every tier                | The labels as a file, and a script                                 |
| [`github-required-check`](github-required-check.md)                       | Every tier                | The job `Required checks`, which waits for all other checks        |
| [`github-format-check`](github-format-check.md)                           | Every tier                | A job that fails when the format task would change a file          |
| [`github-workflow-hygiene`](github-workflow-hygiene.md)                   | Every tier                | A job that checks the workflows and the pins of their actions      |
| [`github-gitleaks-workflow`](github-gitleaks-workflow.md)                 | Every tier                | The secret scan for every pull request                             |
| [`github-dependency-scan-workflow`](github-dependency-scan-workflow.md)   | Every tier                | The dependency scan for every pull request and once a day          |
| [`github-dependabot`](github-dependabot.md)                               | With `updater=dependabot` | `.github/dependabot.yml`                                           |
| [`repository-renovate-config`](repository-renovate-config.md)             | With `updater=renovate`   | `renovate.json`                                                    |
| [`repository-codeowners`](repository-codeowners.md)                       | With `defaultOwner`       | `.github/CODEOWNERS` with a default owner                          |

The pages of the foundations list what each of their tiers installs. The
starter itself writes no file. Every file belongs to one of the packs above,
and the page of that pack describes it.

### What decides whether a part is installed

- **Every tier.** A repository needs these parts before the first pull
  request: a protected default branch with one required check, the checks
  that this check waits for, an update tool, and the rules for coding agents.
  Adding them later means a first cleanup of everything that was merged
  without them.
- **The tier.** In version 1.0.0, the tier changes only what the foundations
  install. The one part that would belong to `core`, the workflow of the
  licence check, is left out. See
  [Turn on the licence check](#turn-on-the-licence-check).
- **A parameter.** A part that a repository needs only under a condition is
  switched by a parameter, at any tier: the update tool by `updater`, and the
  code owners by `defaultOwner`.

### Choices that the starter makes

- **Code owners and the review go together.** With `defaultOwner`, the
  ruleset requires the review of a code owner. A `CODEOWNERS` file without
  that rule only asks for a review.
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

| Parameter      | Type           | Required | Default                 | Use                                                                    |
| -------------- | -------------- | -------- | ----------------------- | ---------------------------------------------------------------------- |
| `projectName`  | string         | Yes      | None                    | The title of `README.md` and of `AGENTS.md`                            |
| `tier`         | enum           | No       | `foundational`          | `foundational`, `core`, or `advanced`                                  |
| `updater`      | enum           | No       | `dependabot`            | `dependabot`, `renovate`, or `none`                                    |
| `ecosystems`   | list of values | No       | `github-actions`, `npm` | With `updater=dependabot`: also `nuget` and `docker`                   |
| `defaultOwner` | string         | No       | None                    | The user or team that owns every file. See [Code owners](#code-owners) |

Pass `-p ecosystems=<name>` once for each ecosystem. A value that you pass
replaces the default, so name every ecosystem that you want.

The installed packs keep their own parameters, and you pass them in the same
command. One of them is required from the `core` tier on:

| Parameter             | Pack                    | Tier       | Use                                                   |
| --------------------- | ----------------------- | ---------- | ----------------------------------------------------- |
| `securityContact`     | `security-disclosure`   | `core`     | Required. Where to report a vulnerability             |
| `requiredApprovals`   | `github-ruleset`        | Every tier | `0`, `1`, or `2`. Use `0` when one person works alone |
| `mergeMethod`         | `github-ruleset`        | Every tier | `squash` or `merge`                                   |
| `scopes`              | `repository-commitlint` | Every tier | The scopes that a commit message may have             |
| `additionalLanguages` | `docs-cspell`           | Every tier | `de` to check German spelling as well                 |
| `formats`             | `agent-mcp-config`      | Every tier | `vscode` to add `.vscode/mcp.json`                    |
| `securityTxt`         | `security-disclosure`   | `core`     | `true` to add `.well-known/security.txt`              |

The pages of the packs list the others. Luna accepts a parameter only when a
pack of the selected tier has it. With the default tier, an install that
passes `securityContact` stops and changes nothing:

```text
error: Parameter 'securityContact' is not declared by the resolved pack graph.
```

Without a required parameter, Luna asks for it, and stops in a terminal that
cannot ask.

A second install of the starter changes nothing. With parameters, the
documented command stops with
`Parameter 'projectName' is not declared by the resolved pack graph.`, and
without parameters it stops with
`Pack 'starter-repository' is already installed.`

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

   When you run a failed job of a pull request again, run the job
   `Required checks` again as well. It does not start on its own.

4. Replace the placeholder text: the sections of `README.md`, the project
   rules at the end of `AGENTS.md`, and the pages below `docs/`.
5. State in `README.md` who owns the repository, or add a licence file. The
   starter installs neither, because the licence is a legal decision. The
   pack `repository-license-mit` adds the MIT licence.
6. With the `core` tier, read `SECURITY.md` and check that every sentence is
   true for your project, review `eng/security/license-policy.json`, and
   [turn on the licence check](#turn-on-the-licence-check).
7. Check the update tool. Dependabot starts when `.github/dependabot.yml` is
   on the default branch. Renovate needs its app or a pipeline that runs it.
   With `updater=none`, decide how the repository gets its updates.
8. Add a server to `.mcp.json` only with an exact version and without a
   secret. See [`agent-mcp-config`](agent-mcp-config.md).
9. With `defaultOwner`, add narrower rules to `.github/CODEOWNERS`, below
   the line `# END Lunapack code owners`.

## What it leaves to the project

The starter leaves out what needs a decision of the project, and what does
not install cleanly next to the other parts yet:

| Topic                    | Pack                                | Why it is not part of the starter                                                           |
| ------------------------ | ----------------------------------- | ------------------------------------------------------------------------------------------- |
| Licence check in CI      | `github-license-check-workflow`     | The check reports three packages of the installed tools right after the install.            |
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

### Turn on the licence check

At the `core` tier, `foundation-security` installs
`eng/security/license-check.ps1` and its policy file. Nothing runs the script
for you. Right after `npm install`, it ends with exit code `1` and reports
three packages that the tools of the documentation foundation bring:

```text
not allowed: @cspell/dict-django 4.1.8 (npm, package-lock.json) has the licence 'WTFPL'.
not allowed: @cspell/dict-en-common-misspellings 2.2.10 (npm, package-lock.json) has the licence 'CC-BY-SA-4.0'.
not allowed: spdx-exceptions 2.5.0 (npm, package-lock.json) has the licence 'CC-BY-3.0'.
```

The version numbers can differ. The first two are word lists of the spelling
check, and the third is a data file that the link check uses. The workflow of
`github-license-check-workflow` runs the same script, so the starter leaves it
out: with it, the job `Required checks` would fail on the first pull request.

To turn the check on:

1. Decide whether these three packages are acceptable for your project. They
   are development tools and are not part of what you ship. If they are,
   record them in `eng/security/license-policy.json`:

   ```json
   {
     "exceptions": [
       {
         "package": "@cspell/dict-django",
         "reason": "Word list of the spelling check. A development tool, not part of what we ship."
       },
       {
         "package": "@cspell/dict-en-common-misspellings",
         "reason": "Word list of the spelling check. A development tool, not part of what we ship."
       },
       {
         "package": "spdx-exceptions",
         "reason": "Data file of the link check. A development tool, not part of what we ship."
       }
     ]
   }
   ```

   Keep the other keys of the file as they are. Write the reasons in your own
   words.

2. Run `./eng/security/license-check.ps1`. It must end with exit code `0`.
3. Install the workflow, and commit both changes:

   ```powershell
   luna install github-license-check-workflow@1.0.0
   ```

The page of [`security-license-check`](security-license-check.md) describes
the policy file.

## Move to a higher tier

Luna does not apply a new `tier` value to an installed pack. A second install
with another tier stops and changes nothing:

```text
error: Parameter 'tier' is not declared by the resolved pack graph.
```

To move up, install the packs that the tier adds. From `foundational` to
`core`:

```powershell
luna install repository-blame-ignore@1.0.0 docs-arc42@1.0.0 docs-adr-exception@1.0.0 docs-link-check@1.0.0 security-license-check@1.0.0
luna install security-disclosure@1.0.0 -p securityContact=mailto:security@example.com
```

Use two commands. Luna checks a parameter against each pack of a command,
and the packs of the first command do not have `securityContact`. The
`advanced` tier adds nothing to `core` in version 1.0.0.

Two files differ from a fresh install at `core`:

- The section "Security checks" in `README.md` does not get the command of
  the licence check. Add the line by hand, below the section.
- `docs/architecture/index.md` has the section "Decisions" before the section
  "Sections". A fresh install has them in the other order. Move one of the
  two marked sections when the order matters to you.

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
  `./lint.ps1` reports it. Delete one of the two titles. At `core`, an
  existing `SECURITY.md` gets a second title in the same way. With
  `defaultOwner`, an existing `.github/CODEOWNERS` gets the section with the
  line `*` at its end, and that line overrides every rule above it. Move the
  section to the top of the file.
- **No check of pull request titles.** Only the Git hook on your computer
  checks commit messages. See
  [What it leaves to the project](#what-it-leaves-to-the-project).
- **No licence check in a pipeline.** See
  [Turn on the licence check](#turn-on-the-licence-check).
- **A page outside the structure.** `repository-commitlint` installs
  `docs/developer/conventional-commits.md`, next to the folder
  `docs/development/` of `docs-structure`, and no page links to it. Link it
  from `docs/development/index.md`.
- **Many notes after the install.** The starter turns off the instructions
  of the parts that it references. Luna has no way to turn off those of the
  parts inside a foundation, so up to 17 of them print before the list of the
  starter.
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
copied files of every pack that it installed. Right after an install into an
empty repository, it leaves:

- `package.json`, `cspell.json`, and `.mcp.json` with keys that the packs
  merged into them, and from the `core` tier on `.remarkrc.json` as well;
- these files without content, because they only had marked sections:
  `.editorconfig`, `.gitattributes`, `.gitignore`, `AGENTS.md`, `CLAUDE.md`,
  `README.md`, `.github/copilot-instructions.md`, `.husky/commit-msg`,
  `.husky/pre-commit`, `docs/index.md`, and the `index.md` in each of
  `docs/adr/`, `docs/architecture/`, `docs/development/`, `docs/domain/`,
  and `docs/operations/`; from the `core` tier on `SECURITY.md`; and with
  `defaultOwner` `.github/CODEOWNERS`;
- `.tools/`, `.husky/_/`, `node_modules/`, and `package-lock.json`;
- everything that was in the repository before the install;
- every setting on GitHub. Remove the required status check from the ruleset
  first, or no pull request can merge.

Delete the empty files by hand. An empty `.github/CODEOWNERS` names no owner.

Uninstall stops with `Managed target '<path>' has changed` when you edited a
file that Luna created or added a section to. That is the normal case after
some weeks of work, because you are meant to fill in most of these files.
Luna deletes none of your text. The pages of the foundations describe how to
uninstall anyway.
