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

| Check        | Reads                                                        | Reports                                                                          |
| ------------ | ------------------------------------------------------------ | -------------------------------------------------------------------------------- |
| `pins`       | `.github/workflows/` and every action file in the repository | An action that is not pinned to a full commit SHA, and an image without a digest |
| `actionlint` | `.github/workflows/`                                         | Errors in a workflow: unknown keys, wrong expressions, unknown runner labels     |
| `zizmor`     | The same files as `pins`, and `.github/dependabot.yml`       | Security problems, such as a value of the event in a shell command               |

An action file is a file named `action.yml` or `action.yaml`, in any folder.
The folders `.git`, `.tools`, and `node_modules` are not searched.

`pins` reports these references when they can change without a commit to
your repository:

| Reference                                                            | Must have                    |
| -------------------------------------------------------------------- | ---------------------------- |
| `uses:` of a step, with an action of another repository              | A full commit SHA, 40 digits |
| `uses:` of a job, with a workflow of another repository              | A full commit SHA, 40 digits |
| `uses: docker://<image>` of a step                                   | A digest, `@sha256:<digest>` |
| `container: <image>` and `container.image` of a job                  | A digest                     |
| `services.<name>.image` of a job                                     | A digest                     |
| `runs.image: docker://<image>` of an action that runs in a container | A digest                     |

`pins` also asks for a commit SHA on the actions of GitHub itself, such as
`actions/checkout`. A tag can be moved to other code, and a commit SHA cannot.
An action or a workflow of the same repository (`./path`) needs no pin, and
neither does a `Dockerfile` of the repository. Write the version as a comment
behind the SHA:

```yaml
uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
```

`pins` reads the files line by line, because PowerShell has no YAML parser.
It finds a key in block style and in flow style, such as
`- { uses: actions/checkout@v4 }`, and a key in quotes. It skips comments and
the text of a block such as `run: |`, so a `uses:` in a shell command is not
reported. [Known limits](#known-limits) lists what it does not read.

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
  request. When the repository has a workflow of one of the five packs in
  [Findings in workflows of other packs](#findings-in-workflows-of-other-packs),
  the check fails until you add the entries that the section shows.
- When your runners have their own labels, name them in
  `.github/actionlint.yaml`. The file allows every configuration variable
  (`vars.NAME`). Replace `null` with a list of names to find a misspelled
  one.
- `.github/zizmor.yml` asks for a Dependabot cooldown of five days at least,
  which is what [`github-dependabot`](github-dependabot.md) writes.
- When your default branch is not `main`, change the branch name under `push`
  in the workflow file.

## Findings in workflows of other packs

Some workflow packs were released before this pack. zizmor reports findings
in the workflow files of five of them, so the check fails in a repository
that has one of these packs installed:

| Pack                                | Workflow file                 | Findings                       |
| ----------------------------------- | ----------------------------- | ------------------------------ |
| `github-commitlint-workflow`        | `pull-request-validation.yml` | `artipacked`, `adhoc-packages` |
| `github-pull-request-gate-workflow` | `pull-request-check-gate.yml` | `artipacked`                   |
| `github-ghcr-publish-workflow`      | `publish-lunapacks-ghcr.yml`  | `artipacked`, `adhoc-packages` |
| `github-acr-publish-workflow`       | `publish-lunapacks-acr.yml`   | `artipacked`, `adhoc-packages` |
| `github-oci-publish-workflow`       | `publish-lunapacks-oci.yml`   | `artipacked`, `adhoc-packages` |

- `artipacked`: the checkout step does not set `persist-credentials: false`,
  so the token of the run stays in the Git configuration of the job.
- `adhoc-packages`: a step installs a package that no lock file pins.

These files belong to their packs. Do not edit them: uninstall and update
then stop. Read both findings in the
[zizmor audit list](https://docs.zizmor.sh/audits/) and decide whether your
project accepts them. To accept them, add the entries for the packs that you
installed below `rules:` in `.github/zizmor.yml`, which belongs to your
project:

```yaml
rules:
  artipacked:
    ignore:
      - pull-request-validation.yml
      - pull-request-check-gate.yml
      - publish-lunapacks-ghcr.yml
      - publish-lunapacks-acr.yml
      - publish-lunapacks-oci.yml
  adhoc-packages:
    ignore:
      - pull-request-validation.yml
      - publish-lunapacks-ghcr.yml
      - publish-lunapacks-acr.yml
      - publish-lunapacks-oci.yml
```

The file already has a `rules:` line. Add only the lines below it. An entry
hides that one finding for the whole file, also when you change the file
later. Every other finding in these files, and both findings in every other
file, are still reported. Remove an entry when a new version of its pack no
longer has the finding.

The workflows of this pack, of [`github-format-check`](github-format-check.md),
of [`github-required-check`](github-required-check.md), and of the three
security workflow packs have no finding.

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
- **`pins` is not a YAML parser.** These are the forms that it does not read
  as YAML does:
  - A reference that is not directly behind its key is reported, also when
    it is pinned: a value on the next line, a value in a block (`uses: >-`),
    and a value behind an anchor or an alias (`uses: &name` and
    `uses: *name`). Write the reference on the line of the key.
  - An image that comes from an expression, such as
    `image: ${{ matrix.image }}`, is not checked.
  - A `uses:` directly below `with`, `env`, `secrets`, `inputs`, `outputs`,
    or `vars` is the name of a value and is not checked. In flow style,
    `pins` does not know the key above, and checks every `uses:`.
  - In flow style, `pins` checks an `image:` anywhere in a job that is
    written in flow style, also when it is an input of an action.
  - Text that looks like a key inside a string over several lines can be
    reported. Text inside a block such as `run: |` is not.
  - A workflow that another repository provides is checked for its own pin
    only. `pins` does not read what that workflow uses.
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
