# security-iac-scan

Scan infrastructure definitions for high and critical misconfigurations.

```powershell
luna install security-iac-scan@1.0.0
```

The pack adds `.github/workflows/security-iac-scan.yml`,
`eng/security/iac-scan.ps1`, and `eng/security/iac-suppressions.json`. It takes
no install parameters. Luna keeps an existing suppressions file.

## Run the scan

The GitHub workflow runs on pull requests and can also run on demand. It
downloads and verifies Trivy 0.77.0 and Bicep 0.50.24 on the runner.
Locally, install those CLIs on `PATH` and run the script with PowerShell 7:

```powershell
./eng/security/iac-scan.ps1
```

The script checks `.tf`, `.tf.json`, and ARM deployment template JSON under
`eng/infrastructure`. It compiles each `.bicep` file separately so each local
module is available for analysis. It skips tool cache contents and fails on
links found during discovery rather than following them. Trivy uses the
checks bundled with the pinned CLI. The script requires a coverage result for
each ARM template and for each Terraform root module. It also checks that
Trivy successfully parsed each Terraform file during a covered module scan.
This applies to clean and output-only definitions too. No deployment,
Terraform initialization, or cloud sign-in is needed. A Bicep build can restore
referenced registry modules; provide the normal build access for those modules.
The scan does not evaluate ARM expressions or traverse resources inside nested
deployments. Use it alongside [`azure-bicep-lint`](azure-bicep-lint.md), which
checks the Bicep source and its linter rules.

Exit code `0` means there were no blocking findings or no supported files,
`1` means at least one unsuppressed high or critical finding, and `2` means the
policy could not be read, compilation failed, or scan coverage is missing. The log shows
the rule ID, severity, and path without the raw source excerpts.

## Suppress a finding

Commit each exception with its exact rule ID and `/`-separated source path
relative to `eng/infrastructure`, plus an owner, reason, and expiry:

```json
[
  {
    "id": "AVD-AZU-0001",
    "path": "modules/storage.bicep",
    "owner": "platform-team",
    "reason": "The project has approved a compensating control.",
    "expires": "2027-12-01"
  }
]
```

Use the ID from the scan output. The exception applies only to that rule in
that file. It stops applying at the start of the expiry date in UTC. Expired,
duplicate, or malformed entries fail the scan even when no corresponding
finding remains. Remove or review the entry before expiry. Inline Trivy and
tfsec ignore comments are rejected, and the script ignores repository Trivy
configuration and native ignore files.
