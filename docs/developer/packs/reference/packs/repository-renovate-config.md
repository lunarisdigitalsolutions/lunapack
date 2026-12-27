# repository-renovate-config

Adds a Renovate configuration: weekly grouped updates, conventional commits
with the type `build`, actions pinned to a digest, lock file maintenance, and
a minimum release age of five days.

```powershell
luna install repository-renovate-config@1.0.0
```

The file configures Renovate and does not run it. Set Renovate up for the
repository: as an app on your Git platform, or as a scheduled pipeline that
you run yourself.

Use Renovate or Dependabot in one repository, not both. Two update tools open
two pull requests for the same update.
[`github-dependabot`](github-dependabot.md) is the pack for Dependabot.

## What it installs

| File            | Adds                        |
| --------------- | --------------------------- |
| `renovate.json` | The Renovate configuration. |

| Setting                          | Effect                                                                      |
| -------------------------------- | --------------------------------------------------------------------------- |
| `config:recommended`             | The base preset of Renovate, with its dependency dashboard                  |
| `helpers:pinGitHubActionDigests` | Actions are pinned to a full commit SHA, with the version as a comment      |
| `:semanticCommits`               | Commit messages follow Conventional Commits                                 |
| `semanticCommitType`             | Every commit and pull request title has the type `build`                    |
| `semanticCommitScope`            | No scope, so no `(deps)` behind the type                                    |
| `commitMessageLowerCase`         | `never`: the title keeps its capital letter, as in `Update`                 |
| `schedule:weekly`                | Renovate opens pull requests once a week                                    |
| `minimumReleaseAge`              | A release is proposed five days after it was published at the earliest      |
| `vulnerabilityAlerts`            | Security updates do not wait for the release age or the schedule            |
| `lockFileMaintenance`            | The lock files are renewed on a schedule                                    |
| `packageRules`                   | One pull request each for the minor, patch, and digest updates of a manager |
| `labels`                         | `dependencies`, and `security` on security updates                          |

Major updates arrive one by one.

### Commit messages and titles

A pull request of Renovate has a title such as
`build: Update dependency example to v1.2.4`, `build: Update npm minor`, or
`build: Lock file maintenance`. These titles pass the commit rules of
`repository-commitlint`, which allow the type `build`, allow a scope only
from the list of the project, and ask for a subject that starts with a
capital letter.

Three settings and one rule give this form, and each is needed:

- Without `semanticCommitType` and the first entry of `packageRules`,
  Renovate uses `chore` and `fix`. The preset `config:recommended` sets these
  two types with package rules of its own, so the configuration needs a
  package rule after them, and not only the setting.
- Without `semanticCommitScope`, Renovate adds the scope `deps`.
- Without `commitMessageLowerCase`, Renovate writes the whole title in lower
  case.

Change the type in both places when your commit rules use another one.

The release age keeps a release away for some days after it was published. A
release that was published with harmful content is often found and removed in
that time.

## Parameters

None.

## How it shares files

The configuration belongs to the project. Luna creates it when it is missing
and keeps an existing file unchanged.

## Known limits

- **The release age is fixed.** The pack has no parameter for the five days.
  Change `minimumReleaseAge` in the file when your project needs another time.
- **Registries without a date.** Renovate holds back a release whose registry
  gives no publication date. See `minimumReleaseAgeBehaviour` in the
  [Renovate documentation](https://docs.renovatebot.com/configuration-options/)
  when a registry that you trust gives none.
- **Security updates.** `vulnerabilityAlerts` needs a platform that gives
  Renovate the alerts, and a Renovate setup with the rights to read them.
- **Other locations.** Renovate also reads `renovate.json5`,
  `.github/renovate.json`, `.renovaterc`, and others. Luna looks only at
  `renovate.json`. Do not install this pack when the repository has a
  configuration in another location.
- **Labels.** The configuration sets the labels and does not describe them.
  [`github-labels`](github-labels.md) has both, with a color and a
  description.

## What uninstall leaves

`luna uninstall repository-renovate-config` deletes the file only when Luna
created it and you did not change it. Uninstall stops with
`Managed target 'renovate.json' has changed` when you edited the file that
Luna created. Rename the file, run the uninstall again, and give the file its
name back when you want to keep it.
