# github-required-check

Adds one job to every pull request that waits for all other checks of the
head commit and reports one result. A ruleset then requires this one job, and
not each check by its name.

```powershell
luna install github-required-check@1.0.0
```

A required check that never reports blocks a pull request for ever. That
happens to a workflow that a path filter leaves out. With this pack you can
add, rename, and filter workflows without a change to the ruleset.

## What it installs

| File                                   | Adds                                                          |
| -------------------------------------- | ------------------------------------------------------------- |
| `.github/workflows/required-check.yml` | The workflow `Required check` with the job `Required checks`. |
| `.github/scripts/required-check.mjs`   | The script that reads the checks and decides.                 |

| Property    | Value                                                          |
| ----------- | -------------------------------------------------------------- |
| Runs on     | Every pull request, also from a fork                           |
| Runner      | `ubuntu-latest`, with the Node.js that the runner has          |
| Permissions | `contents: read`, `checks: read`, `statuses: read`             |
| Token       | The token of the workflow run. No personal token and no secret |
| Actions     | `actions/checkout` 7.0.1, pinned to its full commit SHA        |
| Check name  | `Required checks`                                              |

### How the job decides

The script asks GitHub for the check runs and the commit statuses of the head
commit of the pull request, every 20 seconds.

| What the other checks show                                  | Result of the job                        |
| ----------------------------------------------------------- | ---------------------------------------- |
| All succeeded                                               | Passes                                   |
| Some were skipped by an `if:` condition, or are `neutral`   | Passes                                   |
| A workflow did not start because of a path or branch filter | Passes. Such a workflow has no check run |
| One failed, was cancelled, timed out, or needs an action    | Fails at once                            |
| A commit status is `failure` or `error`                     | Fails at once                            |
| One is queued or still runs                                 | Waits                                    |
| One still runs after 60 minutes                             | Fails, and names the checks              |
| There is no other check                                     | Passes                                   |

- **Workflows that start late.** The job passes only after the same picture
  held for 60 seconds. A check that appears in that time counts, and the 60
  seconds start again.
- **Jobs that ran again.** For each job name, the newest check run counts.
- **The job itself.** It leaves out its own check run, and every check run
  with its own name, so it never waits for itself.

Change the three times in the workflow file: `GATE_SETTLE_SECONDS`,
`GATE_POLL_SECONDS`, and `GATE_TIMEOUT_MINUTES`. Keep `timeout-minutes` of the
job above `GATE_TIMEOUT_MINUTES`.

### After the install

- Make `Required checks` the one required status check of the default branch.
  The pack changes no repository setting.
  [`github-ruleset`](github-ruleset.md) writes a ruleset that requires it.
- When you change the job name, change `name`, `GATE_CHECK_NAME`, and the
  ruleset together.

## Why the job reads the checks

There are two ways to build one final job:

- A job with `needs:` on all other jobs and `if: always()`. It sees only the
  jobs of its own workflow file. A repository whose checks are in several
  workflow files, as the workflow packs install them, needs one more answer.
- A job that asks GitHub for the checks of the commit. It sees every workflow
  file, and checks of other tools. This pack does that.

Use a `needs:` job instead when all your checks are in one workflow file. It
costs no waiting time. Do not install this pack then.

### With `github-pull-request-gate-workflow`

[`github-pull-request-gate-workflow`](https://github.com/lunarisdigitalsolutions/lunapack/blob/main/CATALOG.md)
is an earlier gate with another contract. Install one of the two, not both:
each would wait for, or fail on, the other.

| Point                   | `github-pull-request-gate-workflow`                  | `github-required-check`              |
| ----------------------- | ---------------------------------------------------- | ------------------------------------ |
| Starts                  | When the label `ready-to-merge` is added, or by hand | For every pull request, on each push |
| A check that still runs | Fails                                                | Waits                                |
| A cancelled check       | Does not block                                       | Fails                                |
| No other check          | Fails                                                | Passes                               |
| Needs                   | The label, and `actions/github-script`               | Nothing else                         |

## Parameters

None.

## Known limits

- **A job that you run again.** The gate does not start on its own when you
  run a failed job again. Run the job `Required checks` again as well.
- **Waiting time.** The job holds a runner while it waits. A pull request
  whose checks take 20 minutes uses 20 more runner minutes.
- **Job names.** The gate keeps the newest check run for each name. Two jobs
  with the same name in two workflows hide each other. Give each job its own
  name.
- **The pull request can change the gate.** The workflow and the script come
  from the pull request, like every `pull_request` workflow. A pull request
  can therefore weaken them. Review changes below `.github/`, for example
  with a code owner.
- **Merge queue.** The workflow does not run for the `merge_group` event.
- **Other branches.** The workflow runs for pull requests to every branch.
  Add `branches` below `pull_request` to limit it.

## What uninstall leaves

`luna uninstall github-required-check` deletes both files. It does not change
a ruleset. Remove the required status check `Required checks` first, or no
pull request can merge. Uninstall stops with
`Managed target '<path>' has changed` when you edited a file, for example to
change a time. Restore the installed content first, or move the file away,
uninstall, and delete it.
