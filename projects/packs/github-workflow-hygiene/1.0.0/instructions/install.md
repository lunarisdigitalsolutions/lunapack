## Check the workflows once

Run the check from the repository root. It needs PowerShell 7 or later:

```sh
pwsh ./eng/github/workflow-hygiene.ps1
```

The first run downloads actionlint and zizmor into `.tools/`. Correct what
the check reports before you open a pull request, because the workflow
`Workflow hygiene` runs the same script and fails on a finding.

When your runners have their own labels, or your workflows read
configuration variables, name them in `.github/actionlint.yaml`.

The check reports two zizmor findings, `artipacked` and `adhoc-packages`, in
the workflows of five earlier packs: `github-commitlint-workflow`,
`github-pull-request-gate-workflow`, `github-ghcr-publish-workflow`,
`github-acr-publish-workflow`, and `github-oci-publish-workflow`. Do not edit
those workflow files. The page of `github-workflow-hygiene` shows the entries
for `.github/zizmor.yml` that accept the findings in your project.
