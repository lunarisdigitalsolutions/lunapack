<!-- BEGIN Lunapack security checks -->

## Security checks

The scripts in `eng/security/` check this repository with PowerShell 7 or
later. A commit also runs the secret scan on what is staged.

```sh
pwsh ./eng/security/secret-scan.ps1
pwsh ./eng/security/dependency-scan.ps1
{{~ if tier != "foundational" ~}}
pwsh ./eng/security/license-check.ps1
{{~ end ~}}
```

<!-- END Lunapack security checks -->
