# github-dependabot

Adds a Dependabot configuration for version updates: one check a week for
each package ecosystem, grouped pull requests, commit prefixes that pass the
commit rules of `repository-commitlint`, and a wait of five days for a new
release.

```powershell
luna install github-dependabot@1.0.0 --parameter ecosystems=github-actions --parameter ecosystems=npm
```

Use Dependabot or Renovate in one repository, not both. Two update tools open
two pull requests for the same update.
[`repository-renovate-config`](repository-renovate-config.md) is the pack for
Renovate.

## What it installs

| File                     | Adds                                          |
| ------------------------ | --------------------------------------------- |
| `.github/dependabot.yml` | One entry for each ecosystem that you select. |

Each entry has the same settings:

| Setting        | Value                                                                                               |
| -------------- | --------------------------------------------------------------------------------------------------- |
| Directory      | The repository root                                                                                 |
| Schedule       | Weekly                                                                                              |
| Cooldown       | Five days after the release was published. Security updates do not wait.                            |
| Groups         | One pull request for all minor updates, and one for all patch updates                               |
| Major updates  | One pull request for each dependency                                                                |
| Commit message | `ci: Dependencies:` and a text for GitHub Actions, `build: Dependencies:` and a text for the others |
| Labels         | The default of Dependabot, which includes `dependencies`                                            |

The cooldown keeps a release away for some days after it was published. A
release that was published with harmful content is often found and removed in
that time.

### After the install

- Dependabot reads the file from the default branch, so it starts after the
  file is merged.
- When your package files are not in the repository root, change `directory`,
  or use `directories` with a list.
- To add an ecosystem later, copy one entry in the file and change
  `package-ecosystem`, `directory`, the commit prefix, and the two group
  names. The parameter cannot change a file that exists.

### Commit messages and titles

A pull request of Dependabot has a title such as
`build: Dependencies: bump example from 1.2.3 to 1.2.4` or
`ci: Dependencies: bump the github-actions-minor group with 2 updates`.

The prefix has this form because of how Dependabot writes a title:

- Dependabot puts the prefix before a text that starts with `bump` or
  `update`. It decides from the earlier commits of the repository whether
  that word starts with a capital letter. No setting fixes it.
- The commit rules of `repository-commitlint` ask for a subject that starts
  with a capital letter. With the plain prefix `build`, the title
  `build: bump example from 1.2.3 to 1.2.4` fails that rule.
- With `include: scope`, Dependabot adds the scope `deps` or `deps-dev`. The
  commit rules of `repository-commitlint` allow only the scopes that a
  project selected, and `deps` is not one of them.

The prefix `build: Dependencies:` therefore has no scope and ends with a
word that starts with a capital letter. The subject of the title is then
`Dependencies: bump` or `Dependencies: Bump` and the rest of the text, and
both pass.

When your repository has no such commit rules, replace the prefix in the
file with a shorter one, for example `build`.

## Parameters

| Parameter    | Type           | Required | Default          | Use                                                            |
| ------------ | -------------- | -------- | ---------------- | -------------------------------------------------------------- |
| `ecosystems` | list of values | No       | `github-actions` | One or more of `github-actions`, `npm`, `nuget`, and `docker`. |

Pass `--parameter ecosystems=<name>` once for each ecosystem.

## How it shares files

Dependabot reads one file, and the project owns it. Luna creates it when it is
missing and keeps an existing file unchanged. With an existing file, compare
its settings with the table above by hand.

## Known limits

- **The cooldown is fixed.** The pack has no parameter for the five days.
  Change `default-days` in the file when your project needs another time.
- **Container images.** Dependabot knows the publication date of an image
  only for some registries. For an image of another registry, the cooldown
  has no effect.
- **Security updates.** The file configures version updates. Dependabot alerts
  and security updates are repository settings, and the pack does not change
  them.
- **Four ecosystems.** The parameter offers four of the ecosystems that
  Dependabot supports. Add others in the file.
- **Pull requests of Dependabot.** A workflow that Dependabot starts gets a
  read-only token and no secrets. A check that needs a secret fails there.

## What uninstall leaves

`luna uninstall github-dependabot` deletes the file only when Luna created it
and you did not change it. Uninstall stops with
`Managed target '.github/dependabot.yml' has changed` when you edited the file
that Luna created. Rename the file, run the uninstall again, and give the file
its name back when you want to keep it.
