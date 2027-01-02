# security-container-scan

Check the operating system and application packages in the final Docker image
before pushing it.

```powershell
luna install security-container-scan@1.0.0
```

The pack adds `eng/security/container-scan.ps1` and a local GitHub action.
It takes no install parameters. The scanner needs PowerShell 7, Trivy 0.77.0
on `PATH`, access to the Docker daemon, and access to Trivy's vulnerability
database source to keep the database current.

## Scan the built image

Build or load the image into the local Docker daemon. For example, when using
Buildx in a build job, build with `--load`. Then pass its name and tag or its
image ID:

```powershell
./eng/security/container-scan.ps1 -Image my-app:build
```

In GitHub Actions, add the following step after checkout and the image build,
in the same job. Set up the pinned CLI before the scan:

```yaml
- uses: ./.github/actions/security-container-scan
  with:
    image: my-app:build
```

The scan reads the local Docker image only. It never pulls the target from a
registry or runs it. It reports high and critical vulnerabilities, including
those without a fix. Exit code `0` means none were found, `1` means there were
findings, and `2` means input, dependency, database, or scanner failure. The
pack does not use Trivy configuration or ignore files from the repository.

[`security-dependency-scan`](security-dependency-scan.md) checks source
dependencies. Keep that check alongside the image scan, which also sees the
packages from the final image layers. If the build already pushes directly to a
registry, split that publishing flow before using this scan as a gate.
