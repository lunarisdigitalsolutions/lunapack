---
status: accepted
date: 2026-12-25
decision-makers:
  - Lunaris Engineering
---

# ADR-0127: Keep GitHub Settings in Files and Apply Them With Explicit Scripts

## Context and Problem Statement

The `github` family gets packs for settings that are not files of a
repository: a ruleset for the default branch, and the labels. A pack writes
files, and an install must not change anything outside the project folder. The
same packs add checks that run for every pull request, and one job that a
ruleset can require. Three questions needed one answer for these and for later
packs: how a setting on GitHub gets from a pack to GitHub, where the scripts of
the family live and what their exit codes mean, and how one required job knows
the result of checks that are in several workflow files.

## Decision Drivers

- An install, an update, and an uninstall change nothing on GitHub.
- A person sees every change to a setting before it happens.
- A setting is reviewed like code, in a pull request.
- Use the exit contract of
  [ADR-0126](0126-run-security-scans-as-scripts-with-one-exit-contract.md), so
  that a caller treats every script of a pack the same way.
- Workflow packs install one workflow file each, so the checks of a repository
  are in several workflow files.
- A check that does not start for a pull request must not block it.

## Considered Options

For a setting on GitHub:

- A hook of the pack that calls the GitHub API during the install.
- A workflow that applies the file after every merge.
- A file with the setting, and a script that compares by default and changes
  GitHub only with `-Apply`.

For the one required job:

- A job with `needs:` on all other jobs and `if: always()`.
- A job that reads the checks of the head commit from GitHub.

## Decision Outcome

Chosen options: "A file with the setting, and a script that compares by
default", and "A job that reads the checks of the head commit", because the
first keeps every change to GitHub in the hands of a person with the rights
for it, and the second is the only one that sees the checks of all workflow
files.

- **Settings as files.** A pack for a setting on GitHub installs the setting
  as a file in the form that the GitHub API takes, below `.github/`. The file
  is the source, and it is changed in a pull request.
- **Explicit scripts.** The pack installs a PowerShell 7.4 script at
  `eng/github/<name>.ps1` that uses the GitHub CLI of the person who runs it.
  Without an option, the script is a dry run: it reads from GitHub, prints
  each difference, and changes nothing. Only `-Apply` changes GitHub. An
  action that deletes something that the file does not name needs a second
  option, as `-Prune` of the label script shows. The script changes only what
  the file names, and a second run with `-Apply` finds nothing to do.
- **No automatic apply.** No hook and no workflow of a pack starts such a
  script. The pack has no hook other than an instruction.
- **Exit contract.** `0` means that GitHub matches the file, or that `-Apply`
  succeeded. `1` means that a dry run found a difference. `2` means that the
  script could not run, for example without a sign-in or without the rights.
  The checks of the family that run in a workflow use the same three codes:
  `0` for nothing found, `1` for a finding, `2` for a check that could not
  run.
- **Place.** Every script of the `github` family that a person calls is at
  `eng/github/`. A workflow of a pack only calls such a script, so a
  developer runs the same check. There is one exception:
  `.github/scripts/required-check.mjs` of `github-required-check`. Only its
  workflow runs it. It needs the token and the identity of a workflow run, so
  nobody runs it by hand. It is at `.github/scripts/` so that the workflow
  checks out that one folder and no other file of the pull request, and it
  is JavaScript because it runs with the Node.js of the runner, without a
  package and without PowerShell.
- **Tools.** A check that needs a tool downloads it as ADR-0126 says: at a
  pinned version, with a SHA-256 checksum, into `.tools/`.
- **Triggers.** A workflow of these packs that runs for a pull request uses
  the `pull_request` event, never `pull_request_target`, and asks for read
  permissions only.
- **The required job.** `github-required-check` installs one job that asks
  GitHub for the workflow runs, the check runs, and the commit statuses of
  the head commit, waits until they are complete, and fails when one of them
  failed or was cancelled. A check that was skipped, or that did not start
  because of a path filter, does not block. A ruleset requires this one job
  by name.
- **What the required job counts.** The job never lets one check stand for
  another. Checks are told apart by their app, their workflow run, and their
  name, so the newest attempt of the same job counts, and a job of the same
  name in another workflow counts on its own. The job leaves out only its
  own workflow, which it finds by the ID of its workflow run and not by a
  name. A rate limit of the API is a reason to wait, not to fail.
- **Findings in released workflows.** A check of the family can report a
  finding in a workflow of a pack that was released earlier. A released
  version does not change. The page of the check lists such findings with
  the entries that accept them in a project, the test pins the list, and a
  new version of the earlier pack removes the cause.

### Consequences

- Good, because an install can be tried and undone without an effect on
  GitHub.
- Good, because a difference between the file and GitHub is visible before
  and after every change, and as an exit code for a scheduled check.
- Good, because workflows can be added, renamed, and filtered without a
  change to the ruleset.
- Bad, because a setting is applied by hand, so the file and GitHub can
  differ until someone runs the script.
- Bad, because the scripts need PowerShell 7.4 and the GitHub CLI. Earlier
  versions change an empty argument and an argument with quotes on the way
  to a program.
- Bad, because the required job holds a runner while it waits, and does not
  start again on its own when a failed job is run again.
- Bad, because the workflow and the script of the required job come from the
  pull request, which can therefore change them. A review of changes below
  `.github/` is the guard.

### Confirmation

`scripts/packs/tests/github-governance.test.mjs` runs both scripts against a
stand-in for the GitHub CLI and checks that a run without `-Apply` makes no
changing call, that `-Apply` makes exactly the expected calls, that a second
run makes none, and that each failure gives exit code `2`. It checks that
neither pack has a hook or a workflow that starts its script. It runs the
decision of the required job on simulated sets of checks and workflow runs,
and its requests on simulated answers of GitHub with a rate limit. It
compares what zizmor finds in every workflow of the catalog with a list of
expected findings, and fails on a new finding and on a listed finding that is
gone. Review confirms
that a new pack for a setting on GitHub follows the rules above, and that its
page names the dry run, the rights, and the exit codes.

## Pros and Cons of the Options

### A hook of the pack that calls the GitHub API during the install

- Good, because one command sets up everything.
- Bad, because an install then changes a system outside the project folder,
  with the rights of whoever runs it, and a dry run of the install cannot show
  the change.
- Bad, because an uninstall cannot know which setting to restore.

### A workflow that applies the file after every merge

- Good, because the file and GitHub do not differ for long.
- Bad, because the workflow needs a token with admin rights as a secret of
  the repository.
- Bad, because a merged mistake in the file takes effect at once, for example
  a ruleset that nobody can pass.

### A file with the setting, and a script that compares by default

- Good, because the person with the rights sees the difference first.
- Good, because no token with admin rights is stored.
- Bad, because applying is a manual step.

### A job with `needs:` on all other jobs and `if: always()`

- Good, because it starts when the last job ends and costs no waiting time.
- Good, because it needs no API call and no script.
- Bad, because `needs:` reaches only the jobs of the same workflow file. The
  workflow packs would have to be merged into one file, or called from one
  file that every new pack must change.

### A job that reads the checks of the head commit from GitHub

- Good, because it sees the jobs of every workflow file, and the checks of
  other tools.
- Good, because a new workflow pack needs no change to the job or the ruleset.
- Bad, because it polls and holds a runner.
- Bad, because it must wait a short time for workflows that start late.

## More Information

The first uses are `projects/packs/github-ruleset/1.0.0`,
`projects/packs/github-labels/1.0.0`, and
`projects/packs/github-required-check/1.0.0`. The checks at `eng/github/` are
in `projects/packs/github-format-check/1.0.0` and
`projects/packs/github-workflow-hygiene/1.0.0`. The
[page of `github-required-check`](../../../developer/packs/reference/packs/github-required-check.md)
says when a `needs:` job is the better choice, and how the pack differs from
`github-pull-request-gate-workflow`. The test is described in
[Maintained pack checks](../../development/pack-checks.md#github-governance-test).
