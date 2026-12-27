# foundation-security

Sets up the security checks of a repository: a secret scan that runs before
every commit, a scan of the dependencies for known vulnerabilities, and, with
the `core` tier, a licence check and a published way to report a
vulnerability.

```powershell
luna install foundation-security@1.0.0
```

This command asks for nothing. In a repository whose `README.md` has no title
yet, name the project in addition, as for the other foundations:

```powershell
luna install foundation-security@1.0.0 -p projectName="My project"
```

The Git hook runs on Husky, which is a Node.js package, so the repository gets
a `package.json`, also when it has no other Node.js code. After the install,
run the install command of your Node package manager, such as `npm install`.
It installs Husky and enables the hook in the clone. Every developer runs it
once after cloning.

To check the result, run both scans from the repository root:

```powershell
./eng/security/secret-scan.ps1
./eng/security/dependency-scan.ps1
```

The checks find known patterns and published advisories. They do not show that
a repository is secure, and they decide nothing for you: what to do about a
finding, which exception to accept, and which licences fit your product stay
decisions of your team.

## Requirements

| Requirement | Version          | Needed by                                          |
| ----------- | ---------------- | -------------------------------------------------- |
| PowerShell  | 7 or later       | Every script in `eng/security/`, and the Git hook  |
| Git         | Any              | The secret scan                                    |
| Node.js     | 18 or later      | Husky 9.1.7, which runs the Git hook               |
| npm         | 7 or later       | The scan and the licence check of npm dependencies |
| .NET SDK    | 8.0.100 or later | The scan and the licence check of NuGet packages   |

npm and the .NET SDK are needed only in a repository that has such
dependencies. The secret scan downloads Gitleaks 8.30.1 on its first run and
needs the network for that. The dependency scan needs the network every time.

## Tiers

The `tier` parameter selects how much the pack installs. Each tier includes
the tiers before it.

| Tier           | Install it                                | Adds                                                 |
| -------------- | ----------------------------------------- | ---------------------------------------------------- |
| `foundational` | Before the first feature is built         | The secret scan with its hook, the dependency scan   |
| `core`         | Before the first production release       | The licence check and the security policy            |
| `advanced`     | Later, when scale or maturity asks for it | Nothing yet. `advanced` installs the same as `core`. |

The `core` tier needs a contact for vulnerability reports:

```powershell
luna install foundation-security@1.0.0 -p tier=core -p securityContact=mailto:security@example.com
```

Without `securityContact`, Luna asks for it, and stops in a terminal that
cannot ask.

## What it installs

| Pack                                                                        | Tier           | Adds                                                                |
| --------------------------------------------------------------------------- | -------------- | ------------------------------------------------------------------- |
| [`repository-readme`](repository-readme.md)                                 | `foundational` | A README section with a title, Purpose, Build, Run, and Test        |
| [`husky-gitleaks`](husky-gitleaks.md)                                       | `foundational` | Husky, and a pre-commit step that scans what is staged              |
| [`security-secret-scanning-gitleaks`](security-secret-scanning-gitleaks.md) | `foundational` | `eng/security/secret-scan.ps1` and `.gitleaks.toml`                 |
| [`security-dependency-scan`](security-dependency-scan.md)                   | `foundational` | `eng/security/dependency-scan.ps1` and a file for exceptions        |
| [`security-license-check`](security-license-check.md)                       | `core`         | `eng/security/license-check.ps1` and `license-policy.json`          |
| [`security-disclosure`](security-disclosure.md)                             | `core`         | A security policy in `SECURITY.md`, and `security.txt` when you ask |

The pack itself adds two marked sections:

| File         | Section                                                           |
| ------------ | ----------------------------------------------------------------- |
| `README.md`  | A Security checks heading with the commands of the installed tier |
| `.gitignore` | A line that ignores `node_modules/`                               |

`security-secret-scanning-gitleaks` adds a second section to `.gitignore`, for
the folder `.tools/` that holds the downloaded Gitleaks.

### What runs when

| Check           | Before a commit        | On request                           |
| --------------- | ---------------------- | ------------------------------------ |
| Secret scan     | Yes, on what is staged | `./eng/security/secret-scan.ps1`     |
| Dependency scan | No                     | `./eng/security/dependency-scan.ps1` |
| Licence check   | No                     | `./eng/security/license-check.ps1`   |

The dependency scan and the licence check are not steps of the `lint` task of
[`repository-tasks`](repository-tasks.md). The dependency scan needs the
network, and its result changes when an advisory is published, without a
change to your files. A lint task that fails for that reason would stop work
that has nothing to do with the finding.

### Run the checks in a pipeline

The foundation sets up the checks on the computer of each developer. A hook
can be skipped with `git commit --no-verify`, so run the same scripts in your
pipeline as well. Which pipeline you use does not depend on the tier, so the
workflow packs are not part of the foundation. For GitHub Actions, install
them next to it:

```powershell
luna install github-gitleaks-workflow@1.0.0 github-dependency-scan-workflow@1.0.0
```

With the `core` tier, add
[`github-license-check-workflow`](github-license-check-workflow.md). See
[`github-gitleaks-workflow`](github-gitleaks-workflow.md) and
[`github-dependency-scan-workflow`](github-dependency-scan-workflow.md) for
what each workflow does. On another platform, call the scripts from a job that
has PowerShell 7:

```sh
pwsh ./eng/security/secret-scan.ps1
pwsh ./eng/security/dependency-scan.ps1
```

## Parameters

| Parameter | Type | Required | Default        | Values                             |
| --------- | ---- | -------- | -------------- | ---------------------------------- |
| `tier`    | enum | No       | `foundational` | `foundational`, `core`, `advanced` |

This is the only parameter that the pack declares. The packs it installs keep
their own parameters, which you pass in the same command with `-p`. This also
holds for a parameter that is required at a higher tier only, such as
`securityContact`: the foundation does not declare it again.

| Parameter              | Pack                  | Tier           | Use                                                             |
| ---------------------- | --------------------- | -------------- | --------------------------------------------------------------- |
| `projectName`          | `repository-readme`   | `foundational` | The title of `README.md`. Empty adds no title.                  |
| `prepareCommand`       | `husky`               | `foundational` | The `prepare` script in `package.json`. The default is `husky`. |
| `securityContact`      | `security-disclosure` | `core`         | Required. Where to report a vulnerability.                      |
| `securityPolicyTitle`  | `security-disclosure` | `core`         | `false` for a `SECURITY.md` that already has a title.           |
| `securityTxt`          | `security-disclosure` | `core`         | `true` also installs `.well-known/security.txt`.                |
| `securityTxtExpires`   | `security-disclosure` | `core`         | Required with `securityTxt=true`. When `security.txt` expires.  |
| `securityTxtCanonical` | `security-disclosure` | `core`         | The address at which the site serves `security.txt`.            |
| `securityTxtLanguages` | `security-disclosure` | `core`         | The languages in which reports are read. The default is `en`.   |

Luna accepts such a parameter only in the install that adds its pack. With
the default tier, `security-disclosure` is not installed, and an install that
passes `securityContact` stops and changes nothing:

```text
error: Parameter 'securityContact' is not declared by the resolved pack graph.
```

The same holds for `projectName` when `repository-readme` is already
installed. Leave the parameter out then.

## How it shares files

Every file that several packs write is merged, not replaced. `README.md`,
`.gitignore`, `.husky/pre-commit`, and `SECURITY.md` receive marked sections,
and `package.json` receives JSON keys. Existing content of these files stays.
The pre-commit step is a fragment in `.husky/pre-commit.d/`, which the `husky`
pack loads. See [Share files between packs](../../explanation/shared-files.md).

Luna keeps an existing `.gitleaks.toml`,
`eng/security/dependency-scan-exceptions.json`, and
`eng/security/license-policy.json` unchanged and reports each as skipped.
These three files belong to the project.

The install stops without changing anything when the repository already has
one of the scripts in `eng/security/` or the file
`.husky/pre-commit.d/20-gitleaks.sh` with other content.

## Install with the other foundations

The pack installs together with
[`foundation-repository`](foundation-repository.md) and
[`foundation-documentation`](foundation-documentation.md), in any order. All
three install `repository-readme`, so name the project in the first install
only:

```powershell
luna install foundation-repository@1.0.0 -p projectName="My project"
luna install foundation-documentation@1.0.0
luna install foundation-security@1.0.0
```

With `foundation-repository`, the pre-commit hook runs the secret scan first
and lint-staged second. A commit that stops on a secret has not changed a
file. With `foundation-documentation`, `./lint.ps1` passes on the files that
this pack installs.

## Move to a higher tier

Luna does not apply a new `tier` value to an installed pack. A second install
with another tier stops and changes nothing. To move up, install the packs
that the tier adds. Use two commands, because Luna checks a parameter against
each pack of a command, and `security-license-check` does not have
`securityContact`:

```powershell
luna install security-license-check@1.0.0
luna install security-disclosure@1.0.0 -p securityContact=mailto:security@example.com
```

## Known limits

- The pre-commit hook needs PowerShell 7 and, for the first commit in a clone,
  the network. It stops the commit when either is missing.
- npm dependencies are covered through `package-lock.json`. A repository that
  uses pnpm or Yarn has no such file. The dependency scan and the licence
  check end with exit code `2` there and do not pass.
- The foundation adds Husky to `package.json`. Until you ran `npm install`
  and the lock file exists, the dependency scan ends with exit code `2` and
  names the missing `package-lock.json`.
- The packs install no update bot, no code scanning, and no software bill of
  materials.

Each pack page lists the limits of its check.

## What uninstall leaves

`luna uninstall foundation-security` removes the marked sections and the
copied files of every pack it installed. It leaves:

- `package.json` with the keys that `husky` merged into it;
- files that only had a marked section, such as `SECURITY.md`, as empty files;
- `.gitleaks.toml`, the exceptions file, and the licence policy when they
  existed before the install;
- `.tools/`, `node_modules/`, and the lock file of your package manager.

Uninstall stops with `Managed target '<path>' has changed` when you edited a
file that Luna created. This is the normal case for `.gitleaks.toml`, the
exceptions file, and the licence policy, because you are meant to maintain
them. Luna deletes none of your text. To uninstall anyway, move the file that
Luna names to another place, run the uninstall again, and move the file back
when you want to keep it.
