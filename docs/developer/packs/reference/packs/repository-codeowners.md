# repository-codeowners

Adds a `CODEOWNERS` file with one rule: a default owner for every file. The
file also has commented examples for narrower rules.

```powershell
luna install repository-codeowners@1.0.0 --parameter defaultOwner=@example-org/maintainers
```

A code owner is asked for a review when a pull request changes a file that
the owner owns. The review is required only when a ruleset or a branch
protection rule says so. [`github-ruleset`](github-ruleset.md) has the
parameter `requireCodeOwnerReview` for that.

## What it installs

| File                 | Adds                                        |
| -------------------- | ------------------------------------------- |
| `.github/CODEOWNERS` | A section with the rule `* <defaultOwner>`. |

The section is between the lines `# BEGIN Lunapack code owners` and
`# END Lunapack code owners`. The pack changes no repository setting.

### After the install

- Add your own rules below the `END` line. The last line that matches a file
  decides its owners, so a narrower rule goes below the wider one.
- When the file already had rules, the section is now at the end, and its `*`
  rule wins over every rule above it: every file then has the default owner,
  and the earlier rules have no effect. Move the whole section, from its
  `BEGIN` line to its `END` line, to the top of the file. The comment in the
  section says the same, so the warning is also visible in the file.
- Check that each owner has write access to the repository. GitHub ignores a
  line with an owner that has none.

## Parameters

| Parameter      | Type   | Required | Default | Use                                                                                      |
| -------------- | ------ | -------- | ------- | ---------------------------------------------------------------------------------------- |
| `defaultOwner` | string | Yes      | None    | The user or team that owns every file, such as `@octocat` or `@example-org/maintainers`. |

To name more than one default owner, separate them with a space in the value.

## How it shares files

`.github/CODEOWNERS` is a shared file. Luna writes its section and leaves the
rest of the file as it is. See
[Shared files](../../explanation/shared-files.md).

## Known limits

- **One location.** GitHub reads the first file that it finds in `.github/`,
  the repository root, and `docs/`. When your repository has a `CODEOWNERS`
  file in the root or in `docs/`, GitHub ignores it after the install. Move
  its rules into `.github/CODEOWNERS`, or install with
  `--remap-file .github/CODEOWNERS=CODEOWNERS --save-remap`. See
  [Remap managed targets](../../../remap-targets.md).
- **No check of the owner.** Luna does not check that the owner exists. GitHub
  shows errors of the file on its page in the repository.
- **Other platforms.** The location is the one of GitHub. Other platforms read
  a `CODEOWNERS` file in other locations and with other rules.

## What uninstall leaves

`luna uninstall repository-codeowners` removes the section and keeps the rest
of the file. A file that had only the section stays, and is empty. Uninstall
stops with `Managed target '.github/CODEOWNERS' has changed` when the file
changed after the install, also outside the section. That is normal here,
because you add your own rules. Luna deletes none of your text. To uninstall
anyway, rename the file, run the uninstall again, give the file its name
back, and delete the section by hand.
