## Scan the dependencies

Run the scan with PowerShell 7 or later. It needs the network:

```sh
pwsh ./eng/security/dependency-scan.ps1
```

The scan covers npm when a `package-lock.json` exists, and NuGet when a
solution or a project file exists. A finding of severity high or critical ends
it with exit code 1. Update the package, or decide to accept the advisory for
a time and record that with a reason in
`eng/security/dependency-scan-exceptions.json`.
