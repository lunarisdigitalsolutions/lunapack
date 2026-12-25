## Scan the dependencies

Run the scan with PowerShell 7 or later. It needs the network:

```sh
pwsh ./eng/security/dependency-scan.ps1
```

The scan covers npm through `package-lock.json`, and NuGet when a solution or
a project file exists. A `package.json` that lists dependencies and has no
`package-lock.json` ends the scan with exit code 2, so create the lock file
with `npm install` and commit it.

A finding of severity high or critical ends the scan with exit code 1. Update
the package, or decide to accept the advisory for a time and record that in
`eng/security/dependency-scan-exceptions.json`, with the GHSA identifier, a
reason, and the date on which the exception expires:

```json
{
  "exceptions": [
    {
      "advisory": "GHSA-xxxx-xxxx-xxxx",
      "reason": "The affected function is not called.",
      "expires": "2027-03-31"
    }
  ]
}
```
