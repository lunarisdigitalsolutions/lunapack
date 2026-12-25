## Require the gate job

The workflow `Required check` now runs for every pull request. Its job
`Required checks` passes when every other check of the head commit succeeded
or was skipped.

The pack changes no repository setting. To stop a merge on a failed check,
make `Required checks` the one required status check of the default branch.
The pack `github-ruleset` writes a ruleset that does this.

Give every job in your workflows a name that no other job has. The gate keeps
the newest result for each name.
