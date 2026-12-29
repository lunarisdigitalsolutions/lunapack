# release-notes

Builds the notes of a release from the titles of merged pull requests, with
the generator that GitHub has built in.

```powershell
luna install release-notes@1.0.0
```

The pack has no parameters and no dependencies. The install creates no release
and changes no setting.

| File                                  | Adds                                                    |
| ------------------------------------- | ------------------------------------------------------- |
| `.github/release.yml`                 | The groups of the notes. Luna keeps an existing file.   |
| `.github/workflows/release-notes.yml` | The workflow `Release notes`, which starts only by hand |

## Draft a release

Start the workflow on the branch that you release. Select it in the **Actions**
tab, or pass it with `--ref` to the GitHub CLI. Without `--ref` the CLI uses
the default branch.

```sh
gh workflow run release-notes.yml --ref release/1.2 -f tag=v1.2.0
```

Replace `release/1.2` with your branch, such as `main`. The workflow creates a
draft release for the commit at the tip of that branch. Each entry has the
title, the author and the link of a pull request. Set `previousTag` to start
from another tag than the previous release.

A tag that already exists, without a release, must point at that commit. When it
points at another commit, or GitHub cannot tell, the workflow stops and creates
nothing.

Review the draft and publish it yourself. GitHub creates a missing tag when you
publish. The workflow stops when the tag already has a release or a draft.

`.github/release.yml` also applies to **Generate release notes** on the release
page and to `gh release create --generate-notes`, so a release workflow of your
own gets the same groups.

## Groups

A pull request is listed once, in the first group that has one of its labels:

| Group            | Label             |
| ---------------- | ----------------- |
| Breaking changes | `breaking-change` |
| Deprecated       | `deprecation`     |
| Security         | `security`        |
| Added            | `enhancement`     |
| Fixed            | `bug`             |
| Documentation    | `documentation`   |
| Dependencies     | `dependencies`    |
| Other changes    | Every other one   |

[`github-labels`](github-labels.md) has all of these labels except
`breaking-change` and `deprecation`. Add those two to `.github/labels.json`
when you use them.

GitHub groups by label and not by the type in the title, such as `feat`. A
pull request without a label is still listed, under "Other changes".

The titles are the text of the notes. `github-commitlint-workflow` checks them
on every pull request.

## Permissions

The job has `contents: write`, which GitHub asks for to generate notes and to
save a draft. It checks out no code. GitHub inserts the titles on its side, so
no title reaches a script.

The token of a workflow cannot release a commit that changes workflow files
compared with the default branch. Create that release by hand.

## What uninstall leaves

`luna uninstall release-notes` removes the workflow, and `.github/release.yml`
when Luna created it. Drafts and releases on GitHub stay.
