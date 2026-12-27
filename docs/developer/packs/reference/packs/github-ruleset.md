# github-ruleset

Keeps the protection of the default branch in a file: a GitHub ruleset as
JSON, and a script that shows the difference between the file and the
repository on GitHub. The script changes the repository only when you pass
`-Apply`.

```powershell
luna install github-ruleset@1.0.0
```

The install writes two files and changes nothing on GitHub. No hook and no
workflow runs the script.

## What it installs

| File                                   | Adds                                              |
| -------------------------------------- | ------------------------------------------------- |
| `.github/rulesets/default-branch.json` | The ruleset `Default branch protection`.          |
| `eng/github/apply-ruleset.ps1`         | The script that compares the file and applies it. |

The ruleset targets the default branch, whatever its name, and has these
rules:

| Rule                    | Value                                                                 |
| ----------------------- | --------------------------------------------------------------------- |
| Pull request            | Required. Direct pushes are not possible.                             |
| Approvals               | `requiredApprovals`, by someone other than the person who pushed last |
| Stale approvals         | Dismissed when new commits are pushed                                 |
| Conversations           | Must be resolved                                                      |
| Merge method            | Only `mergeMethod`                                                    |
| Linear history          | Required with `mergeMethod=squash`                                    |
| Status check            | `requiredCheck`, reported by GitHub Actions, on an up-to-date branch  |
| Force push and deletion | Blocked                                                               |
| Bypass list             | Empty. Administrators follow the rules as well                        |

The ruleset requires one status check. The default is the job of
[`github-required-check`](github-required-check.md), which waits for all
other checks. Apply the ruleset only when a workflow reports that check for
every pull request. Otherwise no pull request can merge. The script warns
when no workflow file has a job with that name.

## Compare and apply

The script needs PowerShell 7.4 or later and the
[GitHub CLI](https://cli.github.com) with a sign-in (`gh auth login`).

```powershell
./eng/github/apply-ruleset.ps1
```

This is a dry run. It reads the repository ruleset with the same name and
prints each difference:

```text
apply-ruleset: the ruleset 'Default branch protection' of example-org/example differs from the file.
  + is in the file only, - is on GitHub only, ~ changes from the value on GitHub to the value in the file.
  ~ ruleset.rules[pull_request].parameters.required_approving_review_count: 2 -> 1
  - ruleset.rules[required_signatures]
apply-ruleset: this was a dry run, and nothing was changed. Run the script with -Apply to change the repository.
```

Apply the file when the difference is what you want:

```powershell
./eng/github/apply-ruleset.ps1 -Apply
```

`-Apply` creates the ruleset when the repository has none with that name, and
updates it otherwise. A second run finds nothing to do. Other rulesets stay
as they are.

| Option        | Use                                                                    |
| ------------- | ---------------------------------------------------------------------- |
| `-Apply`      | Change the repository. Without it nothing changes.                     |
| `-Repository` | The repository as `owner/name`. The default is the one of this folder. |
| `-File`       | Another ruleset file.                                                  |

| Rights       | Needed for                                                   |
| ------------ | ------------------------------------------------------------ |
| Read access  | The dry run                                                  |
| Admin rights | `-Apply`. The script checks them before it changes anything. |

| Exit code | Meaning                                                                                                             |
| --------- | ------------------------------------------------------------------------------------------------------------------- |
| `0`       | The repository matches the file, or `-Apply` succeeded.                                                             |
| `1`       | The dry run found a difference.                                                                                     |
| `2`       | The script could not run: no `gh`, no sign-in, no rights, a file with an error, or two rulesets with the same name. |

To change a rule, edit the JSON file, look at the dry run, and apply it. The
[REST API reference for rulesets](https://docs.github.com/en/rest/repos/rules)
lists every rule and its properties.

## Parameters

| Parameter                | Type   | Required | Default           | Use                                                                          |
| ------------------------ | ------ | -------- | ----------------- | ---------------------------------------------------------------------------- |
| `requiredApprovals`      | enum   | No       | `1`               | `0`, `1`, or `2` approvals. Use `0` when one person works on the repository. |
| `mergeMethod`            | enum   | No       | `squash`          | `squash` or `merge`. `squash` also requires a linear history.                |
| `requireCodeOwnerReview` | bool   | No       | `false`           | `true` requires an approval by a code owner.                                 |
| `requireUpToDate`        | bool   | No       | `true`            | `false` lets a branch merge that is behind the default branch.               |
| `requiredCheck`          | string | No       | `Required checks` | The name of the job that must pass.                                          |

With `requiredApprovals=0`, the ruleset still requires a pull request. With
`1` or `2`, the ruleset sets `require_last_push_approval`: the person who
pushed last cannot give the approval. In a team of two, a reviewer who pushes
a commit to the branch can therefore not approve it afterwards. The author
then pushes last, or the ruleset file sets the property to `false`.
[`repository-codeowners`](repository-codeowners.md) adds the file that
`requireCodeOwnerReview` needs.

## Known limits

- **What is compared.** The script compares the name, the target, the
  enforcement, the bypass list, the conditions, and the rules. A property that
  the file does not name and that GitHub fills with `false`, an empty list, or
  nothing is not a difference.
- **Repository settings.** The ruleset does not turn off the other merge
  methods in the repository settings, and it does not change who may push.
- **Merge queue.** The ruleset has no merge queue rule. When you add one,
  the required check must also report for merge groups. The job of
  `github-required-check` does, and it waits there only for workflows that
  have the `merge_group` trigger. See
  [With a merge queue](github-required-check.md#with-a-merge-queue).
- **Plans.** GitHub enforces rulesets in public repositories on every plan. A
  private repository needs a paid plan.
- **Rulesets of an organization.** The script reads and writes rulesets of the
  repository only.
- **GitHub Enterprise Server.** The file names GitHub Actions as the source of
  the status check with `"integration_id": 15368`. Another GitHub host has
  another number. Remove the property there, or change it.
- **More than 100 rulesets.** The script reads the first 100 rulesets of a
  repository.

## What uninstall leaves

`luna uninstall github-ruleset` deletes the two files. It does not change or
delete the ruleset on GitHub. Uninstall stops with
`Managed target '.github/rulesets/default-branch.json' has changed` when you
edited the file. Move the file away, uninstall, and delete it or keep it.
