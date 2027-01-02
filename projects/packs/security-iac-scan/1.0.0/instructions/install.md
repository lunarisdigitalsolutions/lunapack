# Scan infrastructure definitions

Put Terraform, ARM templates, and Bicep source under `eng/infrastructure`.
The installed GitHub workflow scans the files on pull requests. To run it
locally, install Trivy 0.77.0 and the standalone Bicep CLI if needed, then
run `./eng/security/iac-scan.ps1`. The scan fails if discovery encounters links
or Trivy cannot confirm coverage of a definition. Record any exception in
`eng/security/iac-suppressions.json` with an owner, expiry and reason.
