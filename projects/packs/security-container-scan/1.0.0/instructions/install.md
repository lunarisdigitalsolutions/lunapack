# Scan the built image

**Required:** wire the scan into your existing build job. Install Trivy 0.77.0
on `PATH`, build or load the final image into the local Docker daemon, then run
`./eng/security/container-scan.ps1 -Image my-app:build` or the local GitHub
action `./.github/actions/security-container-scan`. Publish the same local
image only after the scan succeeds. If the build pushes directly, split build
and push so no image reaches the registry before the scan.
