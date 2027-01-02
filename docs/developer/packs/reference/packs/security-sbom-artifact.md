# security-sbom-artifact

Generate a CycloneDX JSON software bill of materials (SBOM) for a build's staged
output and retain it with that build.

```powershell
luna install security-sbom-artifact@1.0.0
```

The pack takes no install parameters. It adds a build step script, a local
GitHub action, and a `.gitignore` section for `/artifacts/sbom/`. It does not
change your project's build or publishing workflow.

## Generate the build inventory

Install Trivy 0.77.0 on `PATH` and run the step with PowerShell 7 after staging
the build output. Pass a nonempty directory relative to the repository root.
Use one directory and a distinct name per artifact.

```powershell
./eng/tasks/build.d/90-sbom.ps1 -BuildDirectory artifacts/app -Name my-app
```

The script writes `artifacts/sbom/my-app.cdx.json` and returns `0` on success
or `2` on input or generation failure. The inventory includes packages Trivy
recognizes in that directory. A successful inventory can be empty, for example
when the build strips all supported package metadata. Inspect the SBOM before
relying on it as release evidence.

## Keep it with a GitHub build

**Required:** add this step to the existing build job after checkout, installing
Trivy and staging the artifact. Use the same staged directory as your build
artifact upload.

```yaml
- uses: ./.github/actions/security-sbom-artifact
  with:
    build-directory: artifacts/app
    name: my-app
```

The action uploads `my-app-sbom` to the current workflow run. Retain the matching
application artifact with the same build. No SBOM server, publishing credentials,
deployment, or vulnerability threshold is involved. Review who can download
the workflow artifacts if component names or versions are sensitive.

See the [complete build wiring example](security-container-scan.md#wire-the-github-build)
for an application artifact and its SBOM in the same job.

If you already use [`github-publish-nuget`](github-publish-nuget.md), its
workflow generates a NuGet package inventory. Use this pack for a different
built output. The image scanner checks vulnerabilities in the final image;
an SBOM of a build directory is not an inventory of that image.
