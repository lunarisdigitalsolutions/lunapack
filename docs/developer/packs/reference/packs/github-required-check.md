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

| Property    | Value                                                               |
| ----------- | ------------------------------------------------------------------- |
| Runs on     | Every pull request, also from a fork, and every merge group         |
| Runner      | `ubuntu-latest`, with the Node.js that the runner has               |
| Permissions | `contents: read`, `actions: read`, `checks: read`, `statuses: read` |
| Token       | The token of the workflow run. No personal token and no secret      |
| Actions     | `actions/checkout` 7.0.1, pinned to its full commit SHA             |
| Check name  | `Required checks`                                                   |

### How the job decides

The script asks GitHub for the workflow runs, the check runs, and the commit
statuses of the head commit. It looks every 20 seconds in the first five
minutes, and every 60 seconds after that.

| What the other checks show                                    | Result of the job                                        |
| ------------------------------------------------------------- | -------------------------------------------------------- |
| All succeeded                                                 | Passes                                                   |
| Some were skipped by an `if:` condition, or are `neutral`     | Passes                                                   |
| A workflow did not start because of a path or branch filter   | Passes. Such a workflow has no run                       |
| One failed, was cancelled, timed out, or needs an action      | Fails at once                                            |
| A workflow run ended without success and without a failed job | Fails at once. A workflow file with an error is one case |
| A commit status is `failure` or `error`                       | Fails at once                                            |
| A check or a workflow run is queued or still runs             | Waits                                                    |
| One still runs after 60 minutes                               | Fails, and names the checks                              |
| There is no other check                                       | Passes                                                   |

- **Workflows that start late.** The job waits as long as GitHub lists a
  workflow run of the commit as queued or in progress, also before the jobs
  of that run have a check. For a workflow that GitHub has not listed yet,
  the job passes only after the same picture held for 60 seconds. A check or
  a run that appears in that time counts, and the 60 seconds start again.
- **Jobs that ran again.** When you run a job again, the newest check of that
  job in the same workflow run counts.
- **The same job name in two workflows.** Both count. A successful `build`
  job in one workflow does not hide a failed `build` job in another.
- **A workflow that started again.** When a workflow starts a second time for
  the same commit and the same event, the newest run counts. That happens
  when a pull request is closed and opened again. A run for another event,
  such as `push`, counts on its own.
- **The job itself.** It leaves out every run of its own workflow, which it
  finds by the ID of its workflow run. It leaves out nothing else: a check
  named `Required checks` from another workflow or another tool counts like
  every other check.

Change the times in the workflow file: `GATE_SETTLE_SECONDS`,
`GATE_POLL_SECONDS`, `GATE_SLOW_POLL_SECONDS`, and `GATE_TIMEOUT_MINUTES`.
Keep `timeout-minutes` of the job above `GATE_TIMEOUT_MINUTES`.

### Requests to GitHub

Each look needs three requests to the GitHub API, and one more for each
further 100 workflow runs or checks. The token of a workflow run has 1,000
requests an hour for all workflows of one repository together, and 15,000 in
a repository of a GitHub Enterprise Cloud account.

| The other checks take | Looks | Requests of one gate job |
| --------------------- | ----- | ------------------------ |
| 2 minutes             | 10    | About 30                 |
| 10 minutes            | 22    | About 65                 |
| 60 minutes, the limit | 71    | About 215                |

When the requests of the hour are used up, the job waits until GitHub allows
requests again, and then continues. It also waits when GitHub asks for a
pause with a `retry-after` header. The job fails for this reason only when
the wait would end after `GATE_TIMEOUT_MINUTES`. A repository with many open
pull requests whose checks take long can reach the limit. Raise
`GATE_POLL_SECONDS` and `GATE_SLOW_POLL_SECONDS` then.

### After the install

- Make `Required checks` the one required status check of the default branch.
  The pack changes no repository setting.
  [`github-ruleset`](github-ruleset.md) writes a ruleset that requires it.
- When you change the job name, change `name`, `GATE_CHECK_NAME`, and the
  ruleset together.

### With a merge queue

The workflow also starts for the `merge_group` event. The job then looks at
the commit of the merge group, where GitHub reports the checks of the queue,
and decides in the same way.

For a merge group, GitHub starts only the workflows that have the
`merge_group` trigger. A workflow without it reports nothing for that
commit, and the job does not wait for it, as with a path filter. Add
`merge_group:` below `on:` in every workflow that must pass in the queue.
Without any such workflow, the job passes after 60 seconds.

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
  Running a job again needs write access to the repository. For a pull
  request from a fork, a maintainer does it.
- **Waiting time.** The job holds a runner while it waits. A pull request
  whose checks take 20 minutes uses 20 more runner minutes.
- **A workflow that GitHub lists very late.** The job cannot wait for a
  workflow run that GitHub has not created. When a run appears more than 60
  seconds after all other checks passed, the job has already passed. Raise
  `GATE_SETTLE_SECONDS` when that happens in your repository.
- **A check that waits for a person.** A job that waits for the approval of
  a deployment stays in progress, so the gate waits for it and fails after
  60 minutes.
- **The pull request can change the gate.** The workflow and the script come
  from the pull request, like every `pull_request` workflow. A pull request
  can therefore weaken them. Review changes below `.github/`, for example
  with a code owner.
- **Merge queue.** The gate was tested with simulated answers of GitHub and
  not in a repository with a merge queue. Try one pull request in the queue
  before you rely on it there.
- **Other branches.** The workflow runs for pull requests to every branch.
  Add `branches` below `pull_request` to limit it.

## What uninstall leaves

`luna uninstall github-required-check` deletes both files. It does not change
a ruleset. Remove the required status check `Required checks` first, or no
pull request can merge. Uninstall stops with
`Managed target '<path>' has changed` when you edited a file, for example to
change a time. Restore the installed content first, or move the file away,
uninstall, and delete it.
