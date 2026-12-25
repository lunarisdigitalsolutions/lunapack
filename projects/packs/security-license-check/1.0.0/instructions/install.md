## Check the licences

Review `eng/security/license-policy.json` first. Its `allowed` list is a
common set of permissive licences and a starting point. Which licences fit
your product is a decision for the people who are responsible for it.

Then run the check with PowerShell 7 or later:

```sh
pwsh ./eng/security/license-check.ps1
```

The check covers npm when a `package-lock.json` exists, and NuGet when a
project file exists. For a package that the check reports, replace the
package, add its licence to `allowed`, or add an entry with a reason to
`exceptions`.
