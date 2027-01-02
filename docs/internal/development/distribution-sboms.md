# Distribution SBOMs

LunaPack's release inventory describes the dependencies shipped in each
distribution. Its internal development inventory covers dependencies used for
builds, tests, and tooling, excluding GitHub Actions. Both use CycloneDX JSON.

Generate the inventories on relevant builds of `main` and on releases, including
NuGet previews. Embed the production SBOM in each distribution or attach it to
the image digest. Keep the development SBOM in GitHub Actions artifacts. A
repo-wide inventory must use inputs from the same commit.

The [`security-sbom-artifact`](../../developer/packs/reference/packs/security-sbom-artifact.md)
pack targets projects consuming LunaPack. It inventories a staged build
directory and retains the result in that project's build. The LunaPack
distribution workflows continue to assemble package- and image-specific inventories.

Use the CycloneDX npm and .NET generators for the resolved package graphs, and
check those graphs against the contents of the native CLI and website outputs.
Keep a pack's downstream dependency declarations distinct from its shipped
contents. Validate BOMs before publishing and produce separate license and
vulnerability reports with Trivy. Findings are report-only; missing license
evidence and scanner failures must be visible in the reports.

## Where to look

- A tag release publishes `production.cdx.json` and its constituent inventories
  as GitHub release assets. The five CLI archives, npm packages and NuGet tools
  contain `bom.cdx.json`. In a RID-specific NuGet tool it sits beside the
  executable. The wrapper lists the platform packages as optional dependencies.
- GHCR keeps the Buildx attestation. The CycloneDX OCI attachment identifies
  the pushed image digest and includes both Ubuntu packages and the Linux x64
  application inventory.
- Pages serves `/bom.cdx.json`. The pack workflow retains `pack-inventory` as
  an artifact. There is currently no separate pack publication step.
- In a CLI release run, download `distribution-inventories` for both scopes and
  `inventory-reports` for the raw Trivy JSON, package coverage, license evidence
  and execution status. A NuGet preview includes the five RIDs and NuGet
  wrapper, with no npm wrapper or image. The website and catalog are rebuilt
  from the release commit, which can differ from the live Pages deployment.
- A Pages run audits its own website and catalog snapshot, without borrowing a
  CLI inventory from another run. Build and deployment share the Pages lock.
  The audit starts after that lock is released. Development inventories and
  reports stay in Actions artifacts, subject to repository retention and access
  settings.

## Security and license summaries

Each CI audit and the Monday stable rescan publish a GitHub Actions job summary.
For each audited scope, the summary shows all Critical and High vulnerabilities
with the advisory, package, installed version, known fix, and scanner target.
Lower severities stay in the full `inventory-reports` artifact. Check scanner
coverage and status before treating an empty table as a clean result.

The license section shows only non-compliant licenses and items requiring
review. Edit [`scripts/sbom/license-policy.json`](../../../scripts/sbom/license-policy.json)
to control the SPDX allowlist and denied families. MIT, Apache-2.0, BSD-2-Clause,
BSD-3-Clause, ISC, 0BSD, and Unlicense are allowed. GPL, LGPL, and AGPL are
non-compliant. Missing, conflicting, and unfamiliar declarations need review.
An SPDX `OR` passes if an allowed choice is available; an `AND` passes only
when all required terms are allowed. The full declared license list remains in
`*-licenses.json` in `inventory-reports`.

The advisory PR check compares npm and CLI NuGet lockfiles and the repository's
.NET tool manifest with the PR base. New packages and upgraded versions are
checked against npm and NuGet.org metadata; private or unverifiable sources
need review. From the PR's **Checks** tab, open **PR: Dependency Licenses** and
select **Summary** to see **New and upgraded dependency licenses** or an
incomplete-review notice if checkout or scanning fails. A cancellation or hard
job timeout can prevent that notice from appearing.

Keep the check advisory and non-required. As written, it runs on `pull_request`
with read-only contents access and no repository secrets, uses the script and
policy from the exact base commit, and reads lockfiles from the verified head
as Git objects without executing head code. A PR can change the workflow
definition, so review changes to the workflow, scanner, and policy before
merging. See [the decision record](../architecture/adr/0140-report-pr-dependency-licenses-in-the-actions-summary.md)
for the fork and same-repository distinction.

The workflow does not post PR comments, restore packages, generate an SBOM, or
perform a vulnerability scan. Neither the PR license findings nor CI findings
block a release. Scanner execution errors and empty coverage still fail the
CI audit.

## Publication and retries

Only a main push whose diff includes `projects/cli/` publishes a NuGet preview.
The comparison spans the whole push. `cli-inventory.yml` queues tooling changes
separately so they cannot replace a pending preview. A mixed push runs the
matrix in `cli.yml` only. Tooling-only runs inventory the five matrix packages
without publishing or inventing a wrapper. Tags use the full release path.
Tags with a prerelease suffix use the `next` channel and a GitHub prerelease.

On a tag, the image job checks for an existing GitHub release, pushes the image
and saves the Buildx digest, Linux executable and inventory as `image-inputs`.
The package job checks the staged Linux files against that artifact and repeats
the GitHub release check before publishing npm and NuGet packages. The image
inventory job scans the saved digest after package publication.

Use **Re-run failed jobs** on the original run to reuse a successful image job.
If the runner fails between the registry push and saving the artifact, check
the registry and run logs before retrying. An image job retry or a full rerun
can push a new digest. The workflow never infers a missing digest from a tag.

After assembly, GitHub publication and the report-only audit run independently.
Publication creates a draft, checks every asset digest and publishes only the
complete set. A retry can fill missing assets in a matching Actions draft.
Unexpected drafts, different bytes or incomplete uploads require investigation;
the workflow never overwrites them. A published release is verified read-only.

The weekly scan selects the most recently published stable version. Until the
first stable inventory, a tag that predates the generator receives a visible
skip. Missing inventories on newer releases and failed downloads fail the job.

## Evidence and limits

The NativeAOT inventory records the executable hash and matches runtime assets
in the RID restore target to the compiler response file. Native assets and the
NativeAOT runtime pack are included conservatively. Restore-only packages are
listed separately. This cannot prove which methods survived trimming or which
system libraries will be loaded on a user's machine.

The website uses client chunk resources and emitted asset paths, including
fonts. The remaining installed packages form the website build inventory.
This does not identify third-party code copied into an unrelated source file.
The pack catalog covers tracked files in non-draft versions and exact local
pack references. Check `unresolved-packs.json` for consumer hooks, dependency
templates, unresolved references and suspected vendor files. Consumer scripts
are never executed to resolve their inputs. Standalone CI and local tools are
recorded at their direct pins. Update `scripts/sbom/rollup.py` when CI tool
versions change. Lockfile graphs reflect the runner's installed platforms.

Trivy can omit generic, GitHub and OCI identifiers. Review the coverage lists
alongside findings. A listed package does not guarantee advisory coverage.
License expressions are retained verbatim, and multiple declarations require
review. Missing file-level licenses can include files covered by a pack license.
Scanner execution errors and empty coverage fail the audit job independently
of publication. Schema, graph, payload and revision errors stop the affected
inventory step. A failed late step can leave earlier channels published.

Run `python3 -B -m unittest discover scripts/sbom` with CycloneDX CLI 0.27.2
on `PATH` for graph, staged-package and reporting tests. The CLI distribution
test suite checks workflow boundaries without generating inventories on PRs.
