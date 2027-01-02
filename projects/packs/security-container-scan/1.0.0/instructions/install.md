# Scan the built image

Install Trivy 0.77.0 and make it available on `PATH`. Build the image into
the local Docker daemon and scan it before any push, using
`./eng/security/container-scan.ps1 -Image my-app:build` or the local GitHub
action `./.github/actions/security-container-scan`.
