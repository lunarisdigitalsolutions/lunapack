# github-workflow-hygiene

Checks the GitHub Actions workflows of a repository, for every pull request
and on your computer: with actionlint, with zizmor, and with a check that
every action is pinned to a full commit SHA.

```powershell
luna install github-workflow-hygiene@1.0.0
```

## What it installs

| File                                     | Adds                                                            |
| ---------------------------------------- | --------------------------------------------------------------- |
| `.github/workflows/workflow-hygiene.yml` | The workflow `Workflow hygiene` with the job `Check workflows`. |
| `eng/github/workflow-hygiene.ps1`        | The script that runs the three checks.                          |
| `.github/actionlint.yaml`                | The configuration of actionlint.                                |
| `.github/zizmor.yml`                     | The configuration of zizmor.                                    |
| A section in `.gitignore`                | Ignores `.tools/`, where the script keeps the programs.         |

The job runs `./eng/github/workflow-hygiene.ps1`, the same script that
developers run. The workflow uses no action of either tool.

| Property    | Value                                                        |
| ----------- | ------------------------------------------------------------ |
| Runs on     | Every pull request, every push to `main`, and a manual start |
| Runner      | `ubuntu-latest`, which has PowerShell 7                      |
| Permissions | `contents: read`                                             |
| Actions     | `actions/checkout` 7.0.1, pinned to its full commit SHA      |
| Fails when  | A check reports a finding, or a check cannot run             |

### The three checks

| Check        | Reads                                                              | Reports                                                                          |
| ------------ | ------------------------------------------------------------------ | -------------------------------------------------------------------------------- |
| `pins`       | `.github/workflows/` and the action files below `.github/actions/` | An action that is not pinned to a full commit SHA, and an image without a digest |
| `actionlint` | `.github/workflows/`                                               | Errors in a workflow: unknown keys, wrong expressions, unknown runner labels     |
| `zizmor`     | The same files as `pins`, and `.github/dependabot.yml`             | Security problems, such as a value of the event in a shell command               |

`pins` also asks for a commit SHA on the actions of GitHub itself, such as
`actions/checkout`. A tag can be moved to other code, and a commit SHA cannot.
An action of the same repository (`./path`) needs no pin. Write the version
as a comment behind the SHA:

```yaml
uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
```

The first run downloads actionlint 1.7.12 and zizmor 1.33.1 from their
official releases into `.tools/` and checks the SHA-256 checksum of each
download. The script stops when a checksum differs. Later runs need no
network.

## Run the check yourself

```powershell
./eng/github/workflow-hygiene.ps1
./eng/github/workflow-hygiene.ps1 -Only pins,actionlint
```

The script needs PowerShell 7 or later.

| Exit code | Meaning                                                       |
| --------- | ------------------------------------------------------------- |
| `0`       | No check found anything.                                      |
| `1`       | A check reported a finding.                                   |
| `2`       | A check could not run, for example because a download failed. |

### After the install

- Run the check once, and correct what it reports, before you open a pull
  request.
- When your runners have their own labels, name them in
  `.github/actionlint.yaml`. The file allows every configuration variable
  (`vars.NAME`). Replace `null` with a list of names to find a misspelled
  one.
- `.github/zizmor.yml` asks for a Dependabot cooldown of five days at least,
  which is what [`github-dependabot`](github-dependabot.md) writes.
- When your default branch is not `main`, change the branch name under `push`
  in the workflow file.

## Parameters

None.

## How it shares files

`.gitignore` is a shared file. Luna writes its section and leaves the rest of
the file as it is. Both configuration files belong to the project: Luna
creates them when they are missing and keeps existing files unchanged.

## Known limits

- **Windows on ARM.** zizmor has no download for Windows on ARM. The `zizmor`
  check ends with exit code 2 there. Run `-Only pins,actionlint`, and leave
  the third check to the workflow.
- **Shell scripts in workflows.** actionlint checks `run:` blocks with
  ShellCheck only when `shellcheck` is installed. The runners of GitHub have
  it. Your computer may not, so the job can report more than a local run.
- **New versions of the tools.** The versions and checksums are in the
  script. An update tool does not see them. Change a version and its
  checksums together.
- **No online checks.** zizmor runs without a GitHub token. It does not
  check whether a pinned commit belongs to the action, or whether an action
  has a known vulnerability.
- **A finding is no proof, and no finding is none.** The tools find known
  patterns. They do not replace a review of a workflow change.

## What uninstall leaves

`luna uninstall github-workflow-hygiene` deletes the workflow file and the
script, removes its section from `.gitignore`, and deletes each configuration
file only when Luna created it and you did not change it. The folder
`.tools/` stays. Delete it by hand. Uninstall stops with
`Managed target '<path>' has changed` when you edited one of these files, for
example to name a runner label. Rename the file that Luna names, run the
uninstall again, and give the file its name back when you want to keep it.
