# Enable static security analysis

Before using `.github/workflows/security-sast.yml`, replace its placeholder
matrix row with one row per supported repository language. Set the build mode
and runner for each, and add SDK and build steps for manual builds. Use a public
repository or one with GitHub Code Security. Switch from CodeQL default setup
to advanced setup if adopting this workflow.

**Required for merge blocking:** set a branch ruleset with **Require code
scanning results**, select **CodeQL**, and choose the alert thresholds. A
successful Actions check alone does not block merges with findings.

Run on the default branch and on a pull request. Confirm GitHub's code
scanning tool status lists a current successful analysis for every matrix
language; on the pull request, confirm the merge box evaluates the separate
code scanning rule.
