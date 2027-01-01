# Distribution SBOMs

LunaPack's release inventory describes the dependencies shipped in each
distribution. Its internal development inventory covers dependencies used for
builds, tests, and tooling, excluding GitHub Actions. Both use CycloneDX JSON.

Generate the inventories on relevant builds of `main` and on releases, including
NuGet previews. Embed the production SBOM in each distribution or attach it to
the image digest. Keep the development SBOM in GitHub Actions artifacts. A
repo-wide inventory must use inputs from the same commit.

Use the CycloneDX npm and .NET generators for the resolved package graphs, and
check those graphs against the contents of the native CLI and website outputs.
Keep a pack's downstream dependency declarations distinct from its shipped
contents. Validate BOMs before publishing and produce separate license and
vulnerability reports with Trivy. Findings are report-only; missing license
evidence and scanner failures must be visible in the reports.
