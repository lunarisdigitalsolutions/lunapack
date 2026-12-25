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

## What it installs

| File                                           | Adds                                            |
| ---------------------------------------------- | ----------------------------------------------- |
| `eng/security/dependency-scan.ps1`             | The script that runs the audits.                |
| `eng/security/dependency-scan-exceptions.json` | The advisories that the project accepts, empty. |

### What the scan covers

The script looks at the files that Git tracks and at new files that Git does
not ignore. It scans each ecosystem that it finds, and no other:

| Ecosystem | Scanned when the repository has                      | With                                                 |
| --------- | ---------------------------------------------------- | ---------------------------------------------------- |
| npm       | A `package-lock.json` or `npm-shrinkwrap.json`       | `npm audit`, once for each such file                 |
| NuGet     | A solution (`.sln`, `.slnx`), or else a project file | `dotnet restore` with the NuGet audit, once for each |

Without any of these files, the script prints
`dependency-scan: nothing to scan.` and succeeds.

For NuGet, the script restores each solution with the audit turned on for
direct and transitive packages and for every severity, whatever the project
files set. It forces the restore, so that NuGet asks for the advisories again
when the packages were restored before.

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
dependency-scan: 1 finding(s) of severity high or critical. Update the package, or record an exception with a reason.
```

A registry that does not answer is never a pass. The script then reports which
scan failed, still lists the findings of the other scans, and ends with exit
code `2`.

### Accept an advisory for a time

A finding of severity high or critical needs a decision: update the package,
replace it, or accept the advisory because it does not affect you. To accept
one, add it to `eng/security/dependency-scan-exceptions.json` with a reason:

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

| Key        | Required | Meaning                                                              |
| ---------- | -------- | -------------------------------------------------------------------- |
| `advisory` | Yes      | The identifier at the end of the advisory address, such as a GHSA ID |
| `reason`   | Yes      | Why the project accepts the advisory                                 |
| `expires`  | No       | The last day on which the exception applies, as `YYYY-MM-DD`         |

The scan lists an accepted finding with its reason and does not fail for it.
An exception whose date has passed is not used, and the scan says so. An entry
without a reason ends the scan with exit code `2`. Who may accept an advisory
is a decision for your team.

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
  are not scanned, and the script does not say that they exist.
- NuGet reports nothing for a package source that publishes no vulnerability
  data, which is the case for some private feeds. The scan then passes for the
  packages of that source. Keep `nuget.org` among the sources or the audit
  sources of the repository to get its advisories.
- A private registry or feed needs its credentials in the environment of the
  scan, as for a normal install or restore.
- For NuGet, the list has no advisory title, because the restore output has
  none.
- Other ecosystems, container images, and the operating system are not
  scanned.

## What uninstall leaves

`luna uninstall security-dependency-scan` deletes the script. It deletes the
exceptions file only when Luna created it and you did not change it. Uninstall
stops with `Managed target '<path>' has changed` when you added an exception
to the file that Luna created. Rename the file, run the uninstall again, and
give the file its name back when you want to keep it.
