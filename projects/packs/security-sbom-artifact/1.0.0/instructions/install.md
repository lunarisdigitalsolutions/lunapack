# Keep a build SBOM

**Required:** wire the SBOM step into your existing build job. Install Trivy
0.77.0 on `PATH`, then call
`./eng/tasks/build.d/90-sbom.ps1 -BuildDirectory <folder> -Name <artifact>`
after staging the build output. Retain `artifacts/sbom/<artifact>.cdx.json`
with that output. In GitHub Actions use
`./.github/actions/security-sbom-artifact` in the same job that stages and
retains the build output; the action uploads the SBOM to that workflow run.
