## Finish the security setup

Run the install command of the repository's Node package manager, such as
`npm install`. It installs Husky and enables the Git hooks in this clone.
Every developer runs it once after cloning. Commit `package.json` and the lock
file; `node_modules/` is ignored.

Then run both scans once from the repository root, with PowerShell 7 or later.
The dependency scan needs the lock file that the install command wrote:

```sh
pwsh ./eng/security/secret-scan.ps1
pwsh ./eng/security/dependency-scan.ps1
```

The first scan reads the whole Git history. Treat every finding as a leaked
secret: revoke it and replace it. From now on, each commit scans what is
staged.

With the `core` tier, also review `eng/security/license-policy.json` and
`SECURITY.md`, and run `pwsh ./eng/security/license-check.ps1`.

The checks run on your computer. To run them for every pull request as well,
call the same scripts from your pipeline. For GitHub Actions, the packs
`github-gitleaks-workflow`, `github-dependency-scan-workflow`, and
`github-license-check-workflow` add the workflows.
