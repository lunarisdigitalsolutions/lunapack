## Require the gate job

The workflow `Required check` now runs for every pull request. Its job
`Required checks` passes when every other check of the head commit succeeded
or was skipped.

The pack changes no repository setting. To stop a merge on a failed check,
make `Required checks` the one required status check of the default branch.
The pack `github-ruleset` writes a ruleset that does this.

When you run a failed job again, run the job `Required checks` again as
well. It does not start on its own.

The workflow also starts for a merge queue. There it waits only for the
workflows that have the `merge_group` trigger.
