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

**Required:** call the scanner in the existing build job. Installing the pack
adds the script and local action; the pack does not start a build or change
your publishing workflow.

Build or load the image into the local Docker daemon. For example, when using
Buildx in a build job, build with `--load`. Then pass its name and tag or its
image ID:

```powershell
./eng/security/container-scan.ps1 -Image my-app:build
```

## Wire the GitHub build

The example shows where to wire both this action and the optional
[`security-sbom-artifact`](security-sbom-artifact.md) action into an existing
build. Substitute your build command, staged output directory, Dockerfile and
image name. Keep your existing trusted-event conditions and registry login.
Run the scan on pull requests, then publish only from your existing trusted
publishing job or step after the scan passes. If you publish in a separate
job, carry over the scanned image as an archive, verify the loaded image ID,
and require the scan job to pass.

```yaml
name: Build and verify

on:
  pull_request:
  push:
    branches: [main]

permissions:
  contents: read

jobs:
  build:
    runs-on: ubuntu-latest
    env:
      IMAGE: registry.example/my-app:${{ github.sha }}
      BUILD_OUTPUT: artifacts/my-app
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
        with:
          persist-credentials: false

      - name: Install pinned Trivy
        run: |
          tool_dir="$(mktemp -d "$RUNNER_TEMP/trivy.XXXXXX")"
          cd "$tool_dir"
          curl --fail --silent --show-error --location --retry 3 \
            --output trivy.tar.gz \
            https://github.com/aquasecurity/trivy/releases/download/v0.77.0/trivy_0.77.0_Linux-64bit.tar.gz
          echo 'c9504e6ff8184b91e8e7266c84ad8538f76347f1e5488e07cb083855883cd9a6  trivy.tar.gz' | sha256sum --check
          tar -xzf trivy.tar.gz trivy
          echo "$tool_dir" >> "$GITHUB_PATH"

      - name: Stage existing build output
        run: ./eng/build.sh "$BUILD_OUTPUT"

      - name: Keep build output
        uses: actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9 # v7.0.2
        with:
          name: my-app
          path: ${{ env.BUILD_OUTPUT }}
          if-no-files-found: error

      - name: Keep SBOM with this build
        uses: ./.github/actions/security-sbom-artifact
        with:
          build-directory: ${{ env.BUILD_OUTPUT }}
          name: my-app

      - name: Build final local image
        run: docker buildx build --load --tag "$IMAGE" .

      - name: Scan final local image
        uses: ./.github/actions/security-container-scan
        with:
          image: ${{ env.IMAGE }}

      # Keep the existing registry login after the scan under the same condition.
      - name: Publish scanned image
        if: github.event_name == 'push' && github.ref == 'refs/heads/main'
        run: docker push "$IMAGE"
```

For multi-platform images, load and scan each platform image before pushing
any of them or publishing the manifest.

The scan reads the local Docker image only. It never pulls the target from a
registry or runs it. It reports high and critical vulnerabilities, including
those without a fix. Exit code `0` means none were found, `1` means there were
findings, and `2` means input, dependency, database, or scanner failure. The
pack does not use Trivy configuration or ignore files from the repository.

[`security-dependency-scan`](security-dependency-scan.md) checks source
dependencies. Keep that check alongside the image scan, which also sees the
packages from the final image layers. If the build already pushes directly to a
registry, split that publishing flow before using this scan as a gate.
