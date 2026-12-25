## Check the licences

Review `eng/security/license-policy.json` first. Its `allowed` list is a
common set of permissive licences and a starting point. Which licences fit
your product is a decision for the people who are responsible for it.

Then run the check with PowerShell 7 or later:

```sh
pwsh ./eng/security/license-check.ps1
```

The check covers npm through `package-lock.json`, and NuGet when a project
file exists. A `package.json` that lists dependencies and has no
`package-lock.json` ends the check with exit code 2. Install the npm packages
first, for example with `npm ci`: the check reads the licence of some older
packages from the installed package.

For a package that the check reports, replace the
package, add its licence to `allowed`, or add an entry with a reason to
`exceptions`.
