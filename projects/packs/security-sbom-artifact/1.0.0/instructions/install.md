# Keep a build SBOM

Install Trivy 0.77.0 and put it on `PATH`. After the build stages its outputs,
call `./eng/tasks/build.d/90-sbom.ps1 -BuildDirectory <folder> -Name <artifact>`
and retain `artifacts/sbom/<artifact>.cdx.json` with the build. In GitHub Actions
use `./.github/actions/security-sbom-artifact` after the build to upload the SBOM
as a workflow artifact.
