# security-dependency-scan

Checks the npm and NuGet dependencies of a repository for known
vulnerabilities, with the audit of each package manager. A finding of severity
high or critical fails the scan. Findings of lower severity are listed.

```powershell
luna install security-dependency-scan@1.0.0
```

Run the scan from the repository root. It needs the network:

```powershell
./eng/security/dependency-scan.ps1
```

The scan compares your dependencies with published advisories. A clean scan
does not show that the dependencies have no vulnerability.

## Requirements

| Requirement | Version          | Needed for                         |
| ----------- | ---------------- | ---------------------------------- |
| PowerShell  | 7 or later       | The script                         |
| npm         | 7 or later       | A repository with npm dependencies |
| .NET SDK    | 8.0.100 or later | A repository with NuGet packages   |

The NuGet part reads the JSON output of `dotnet list package`, which exists
from .NET SDK 7.0.200 on. The script was run with .NET SDK 8, 9, 10, and 11.

## What it installs

| File                                           | Adds                                            |
| ---------------------------------------------- | ----------------------------------------------- |
| `eng/security/dependency-scan.ps1`             | The script that runs the audits.                |
| `eng/security/dependency-scan-exceptions.json` | The advisories that the project accepts, empty. |

### What the scan covers

The script looks at the files that Git tracks and at new files that Git does
not ignore. It scans each ecosystem that it finds, and no other:

| Ecosystem | Scanned when the repository has                                                  | With                                                         |
| --------- | -------------------------------------------------------------------------------- | ------------------------------------------------------------ |
| npm       | A `package-lock.json` or `npm-shrinkwrap.json`                                   | `npm audit`, once for each such file                         |
| NuGet     | A solution (`.sln`, `.slnx`) or a project file (`.csproj`, `.fsproj`, `.vbproj`) | `dotnet list package --vulnerable`, after a `dotnet restore` |

Without any of these files, and without a `package.json` that lists
dependencies, the script prints `dependency-scan: nothing to scan.` and
succeeds.

**npm.** A `package.json` that lists dependencies needs a `package-lock.json`
or `npm-shrinkwrap.json` in the same folder, or has to be a workspace that
the lock file of a folder above it lists. Otherwise the scan ends with exit
code `2` and names the file, because it cannot scan those dependencies. This
is the case for a repository that uses pnpm or Yarn, for a lock file that Git
ignores, and for a lock file that was never created. A `package.json` without
dependencies needs no lock file.

**NuGet.** The script scans every solution, and every project that no
solution contains. For each of them it runs two commands:

1. `dotnet restore` with the NuGet audit of the restore turned off. The
   restore only gets the packages.
2. `dotnet list package --vulnerable --include-transitive --format json`,
   which asks the package sources for the advisories of every direct and
   transitive package. The script reads the JSON output.

Settings in a project file that hide audit warnings of a restore do not
change the result of the scan. `dotnet list package` reads neither
`NoWarn` nor `NuGetAuditSuppress`, so a finding that a project hides with
`<NoWarn>NU1903</NoWarn>` or with a `NuGetAuditSuppress` item is still listed
and still blocks. A project that treats warnings as errors is scanned like
any other. The only way to accept an advisory is the exceptions file below.

### Results

| Exit code | Meaning                                                              |
| --------- | -------------------------------------------------------------------- |
| `0`       | No finding of severity high or critical that is not accepted.        |
| `1`       | At least one such finding.                                           |
| `2`       | A scan could not run, for example because a registry did not answer. |

Each finding is one line with its severity, package, advisory, and state:

```text
dependency-scan: npm audit for package-lock.json
  high: example-package <2.0.0 in npm (package-lock.json). Example title. https://github.com/advisories/GHSA-xxxx-xxxx-xxxx [blocks]
  moderate: other-package <1.4.0 in npm (package-lock.json). Other title. https://github.com/advisories/GHSA-yyyy-yyyy-yyyy [reported]
dependency-scan: 1 finding(s) of severity high or critical. Update the package, or record an exception with a reason and a date.
```

A registry that does not answer is never a pass. The script then reports which
scan failed, still lists the findings of the other scans, and ends with exit
code `2`.

### Accept an advisory for a time

A finding of severity high or critical needs a decision: update the package,
replace it, or accept the advisory because it does not affect you. To accept
one, add it to `eng/security/dependency-scan-exceptions.json` with a reason
and the date on which the decision is looked at again:

```json
{
  "exceptions": [
    {
      "advisory": "GHSA-xxxx-xxxx-xxxx",
      "reason": "The affected function is not called. Update planned with the next release.",
      "expires": "2027-03-31"
    }
  ]
}
```

| Key        | Required | Meaning                                                                               |
| ---------- | -------- | ------------------------------------------------------------------------------------- |
| `advisory` | Yes      | The GHSA identifier at the end of the advisory address, such as `GHSA-xxxx-xxxx-xxxx` |
| `reason`   | Yes      | Why the project accepts the advisory                                                  |
| `expires`  | Yes      | The last day on which the exception applies, as `YYYY-MM-DD`                          |

The scan lists an accepted finding with its reason and does not fail for it.

- **Every exception expires.** An entry without `expires`, or with a date in
  another form, ends the scan with exit code `2`. After the date, the
  exception is not used, the scan says so, and the finding blocks again.
- **An entry without a reason** ends the scan with exit code `2`.
- **The identifier is the GHSA ID** that the scan prints. npm and NuGet name
  an advisory by that ID and not by its CVE number, so the scan could never
  match a CVE number. An entry with one ends the scan with exit code `2`. For
  an advisory whose address has no GHSA ID, write the whole address.
- **An exception that matches no finding** is reported with a warning, and
  the scan still passes. The package was updated, or the ID has a typing
  mistake. Remove the entry.

Who may accept an advisory, and for how long, is a decision for your team.

## Parameters

None.

## How it shares files

The pack writes two files of its own and merges into none. Luna keeps an
existing `eng/security/dependency-scan-exceptions.json` unchanged and reports
it as skipped.

The scan is not a step of the `lint` task of
[`repository-tasks`](repository-tasks.md), because it needs the network and
its result changes when an advisory is published. Run it on request and in a
pipeline. For GitHub Actions, see
[`github-dependency-scan-workflow`](github-dependency-scan-workflow.md).

## Known limits

- npm is covered through its lock file. Dependencies that pnpm or Yarn manage
  are not scanned. The scan ends with exit code `2` for them and does not
  pass.
- Every `package.json` with dependencies that Git does not ignore needs a
  lock file, also one in a folder with examples or test data. The scan has no
  setting that leaves a folder out.
- NuGet reports nothing for a package source that publishes no vulnerability
  data, which is the case for some private feeds. The scan then passes for the
  packages of that source. Keep `nuget.org` among the package sources of the
  repository to get its advisories.
- `dotnet list package` reads the `auditSources` of a `nuget.config` from
  .NET SDK 9.0.300 on, and asks them instead of the package sources. An
  earlier SDK asks the package sources only.
- A private registry or feed needs its credentials in the environment of the
  scan, as for a normal install or restore.
- For NuGet, the list has no advisory title, because NuGet reports none.
- Other ecosystems, container images, and the operating system are not
  scanned.

## What uninstall leaves

`luna uninstall security-dependency-scan` deletes the script. It deletes the
exceptions file only when Luna created it and you did not change it. Uninstall
stops with `Managed target '<path>' has changed` when you added an exception
to the file that Luna created. Rename the file, run the uninstall again, and
give the file its name back when you want to keep it.
