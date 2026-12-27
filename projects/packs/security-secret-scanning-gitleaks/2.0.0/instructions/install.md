## Scan for secrets

Scan the whole Git history once, with PowerShell 7 or later:

```sh
pwsh ./eng/security/secret-scan.ps1
```

The first run downloads Gitleaks 8.30.1 into `.tools/` and checks its SHA-256
checksum. Treat every finding as a leaked secret: revoke it and replace it. Add
an entry to the allow list in `.gitleaks.toml` only for a value that is not a
secret, and write down why.

To scan what is staged for the next commit, run
`pwsh ./eng/security/secret-scan.ps1 -Scope staged`.

Exit code 1 means a finding. Exit code 2 means that the scan could not run,
for example because `.gitleaks.toml` has an error.
