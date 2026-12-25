# Scans what is staged for secrets. The commit stops on a finding, and also
# when the scan cannot run.
if ! command -v pwsh >/dev/null 2>&1; then
  echo "secret-scan: the secret scan needs PowerShell 7 (pwsh), and it is not installed. Install it from https://aka.ms/install-powershell and commit again." >&2
  exit 1
fi
pwsh -NoLogo -NoProfile -File eng/security/secret-scan.ps1 -Scope staged
