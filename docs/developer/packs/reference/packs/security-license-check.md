# security-license-check

Checks the licences of npm and NuGet dependencies against a policy that the
project owns: a list of allowed licences, and exceptions for single packages
with a reason. The check fails and names each package whose licence the
policy does not allow.

```powershell
luna install security-license-check@1.0.0
```

Review the policy in `eng/security/license-policy.json`, then run the check
from the repository root:

```powershell
./eng/security/license-check.ps1
```

The check compares what each package states about itself with your list. It
is not legal advice, and a passing check does not show that you meet the terms
of a licence. Which licences fit your product is a decision for the people who
are responsible for it.

## Requirements

| Requirement | Version          | Needed for                         |
| ----------- | ---------------- | ---------------------------------- |
| PowerShell  | 7 or later       | The script                         |
| npm         | 7 or later       | A repository with npm dependencies |
| .NET SDK    | 8.0.100 or later | A repository with NuGet packages   |

The script uses no further tool. It reads the licence data that npm and NuGet
already keep, so the pack adds no dependency of its own.

## What it installs

| File                               | Adds                                                       |
| ---------------------------------- | ---------------------------------------------------------- |
| `eng/security/license-check.ps1`   | The script that reads the licences and applies the policy. |
| `eng/security/license-policy.json` | The policy, with a list of common permissive licences.     |

### What the check covers

The script looks at the files that Git tracks and at new files that Git does
not ignore:

| Ecosystem | Checked when the repository has                  | The licence comes from                                   |
| --------- | ------------------------------------------------ | -------------------------------------------------------- |
| npm       | A `package-lock.json` or `npm-shrinkwrap.json`   | The `license` value of each package in the lock file     |
| NuGet     | A project file (`.csproj`, `.fsproj`, `.vbproj`) | The `.nuspec` file of each direct and transitive package |

Without any of these files, and without a `package.json` that lists
dependencies, the script prints `license-check: nothing to check.` and
succeeds.

A `package.json` that lists dependencies needs a `package-lock.json` or
`npm-shrinkwrap.json` in the same folder, or has to be a workspace that the
lock file of a folder above it lists. Otherwise the check ends with exit code
`2` and names the file, because it cannot read the licences of those
dependencies. This is the case for a repository that uses pnpm or Yarn, and
for a lock file that Git ignores.

- **npm.** Every package in the lock file is checked, including development
  dependencies. npm writes the licence into the lock file when the package
  states it as one `license` text. For such packages, nothing needs to be
  installed. A package that states its licence in an older form, as a
  `licenses` list or as an object, has no licence in the lock file. The script
  then reads the `package.json` of the installed package. When the package is
  not installed, it does not pass, and the report says so. Run `npm ci` before
  the check to avoid this. The lock file must be in the format of npm 7 or
  later. An older one gives exit code `2`.
- **NuGet.** The script runs `dotnet restore` for each project, which needs
  the network unless the packages are in the local cache. The restore runs
  without the NuGet audit, which is the task of
  [`security-dependency-scan`](security-dependency-scan.md). It then reads the
  licence expression of each package. For an older package that only has a
  licence address, it knows the addresses of `licenses.nuget.org` and the ones
  that you map under `licenseUrls` in the policy.

### The policy

```json
{
  "allowed": ["Apache-2.0", "BSD-3-Clause", "MIT"],
  "licenseUrls": {
    "https://example.com/licenses/product-license.html": "MIT"
  },
  "exceptions": [
    {
      "package": "example-package",
      "version": "1.4.2",
      "reason": "Build tool. It is not part of what we ship."
    }
  ]
}
```

| Key           | Meaning                                                                                     |
| ------------- | ------------------------------------------------------------------------------------------- |
| `allowed`     | SPDX licence identifiers that a dependency may have. Upper and lower case do not matter.    |
| `licenseUrls` | Licence addresses of NuGet packages without a licence expression, each with its identifier. |
| `exceptions`  | Packages that pass whatever their licence. `package` and `reason` are required.             |

An exception without `version` covers every version of the package. An
exception without a reason ends the check with exit code `2`.

The installed policy allows these identifiers: `0BSD`, `Apache-2.0`,
`BlueOak-1.0.0`, `BSD-2-Clause`, `BSD-3-Clause`, `BSL-1.0`, `CC-BY-4.0`,
`CC0-1.0`, `ISC`, `MIT`, `MIT-0`, `PostgreSQL`, `PSF-2.0`, `Python-2.0`,
`Unicode-3.0`, `Unicode-DFS-2016`, `Unlicense`, and `Zlib`. This is a common
set of permissive licences and a starting point. Change it to what your
organization allows.

A package states its licence as an SPDX expression. The check reads it like
this:

| Expression                       | Passes when                                            |
| -------------------------------- | ------------------------------------------------------ |
| `MIT`                            | `MIT` is allowed.                                      |
| `(MIT OR GPL-3.0-only)`          | One of the two is allowed.                             |
| `MIT AND BSD-3-Clause`           | Both are allowed.                                      |
| `Apache-2.0 WITH LLVM-exception` | The list has exactly `Apache-2.0 WITH LLVM-exception`. |
| `GPL-2.0+`                       | The list has `GPL-2.0+` or `GPL-2.0`.                  |
| No licence, or other text        | Never. The package needs an exception.                 |

### Results

| Exit code | Meaning                                                                                                                 |
| --------- | ----------------------------------------------------------------------------------------------------------------------- |
| `0`       | Every licence is allowed or has an exception.                                                                           |
| `1`       | At least one package did not pass.                                                                                      |
| `2`       | The check could not run: no policy, an invalid policy, a restore that failed, or dependencies without an npm lock file. |

```text
license-check: 214 package(s) in package-lock.json
  exception: example-package 1.4.2 (npm, package-lock.json) has the licence 'GPL-3.0-only'. Reason: Build tool. It is not part of what we ship.
  not allowed: other-package 2.0.0 (npm, package-lock.json) has the licence 'AGPL-3.0-only'.
license-check: 1 package(s) have a licence that eng/security/license-policy.json does not allow. Replace the package, allow the licence, or record an exception with a reason.
```

## Parameters

None.

## How it shares files

The pack writes two files of its own and merges into none. Luna keeps an
existing `eng/security/license-policy.json` unchanged and reports it as
skipped.

The check is not a step of the `lint` task of
[`repository-tasks`](repository-tasks.md), because the NuGet part restores
packages. Run it on request and in a pipeline. For GitHub Actions, see
[`github-license-check-workflow`](github-license-check-workflow.md).

## Known limits

- The check trusts what a package states. It does not read licence texts and
  does not compare them with the stated identifier.
- A NuGet package that ships its licence as a file, or that has a licence
  address that the policy does not map, does not pass. Read its licence and
  add an exception or a `licenseUrls` entry.
- Dependencies that pnpm or Yarn manage are not checked. The check ends with
  exit code `2` for them and does not pass.
- Every `package.json` with dependencies that Git does not ignore needs a
  lock file, also one in a folder with examples or test data. The check has no
  setting that leaves a folder out.
- An exception has no expiry date. A licence does not change for a released
  version, so an exception for one version stays true. An exception without
  `version` also covers later versions, whose licence can differ.
- npm development dependencies are checked like the others. NuGet has no such
  mark, so every package of a project is checked.
- The check produces no list of licences and notices for your deliverable.

## What uninstall leaves

`luna uninstall security-license-check` deletes the script. It deletes the
policy only when Luna created it and you did not change it. Uninstall stops
with `Managed target '<path>' has changed` when you edited the policy that
Luna created. Rename the file, run the uninstall again, and give the file its
name back when you want to keep it.
