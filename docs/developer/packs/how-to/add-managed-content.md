# Add managed content

Choose selectors and conflict strategies for files a pack owns in consumer
projects.

Start in an empty pack directory with a synthetic ID that cannot collide with a
maintained repository pack:

```powershell
luna pack init --id example-documentation-standard `
  --author "Example Engineering" `
  --license MIT
```

The generated `pack.yml` contains only required author, ID, license, and version
properties. Subsequent authoring commands load that minimal manifest and add
only requested declarations.

## Select files

Use a file selector for one source and a directory or glob for a set:

```powershell
luna pack add file targets/.editorconfig --target .editorconfig
luna pack add directory targets/docs --target docs/standards
luna pack add glob 'targets/config/**/*.json' --target config
```

Directory and glob matches retain their paths below the target. Use repeatable
`--exclude` patterns to remove matches:

```powershell
luna pack add directory targets/docs `
  --target docs/standards `
  --exclude '**/drafts/**' `
  --exclude '**/*.internal.md'
```

`--flatten` places every selected file directly below the target. Use it only
when selected file names are unique. File selectors do not accept `--exclude`
or `--flatten`.

## Choose a strategy

Set a strategy as `<type>:<method>`:

```powershell
luna pack add file targets/.editorconfig `
  --target .editorconfig `
  --strategy copy:fail-if-exists
luna pack add file fragments/.gitignore/example-documentation-standard.gitignore `
  --target .gitignore `
  --strategy merge:lines
```

Copy methods control conflicts with an existing target. Every method creates
an absent target and records it as managed. An omitted strategy is
`copy:overwrite`.

The first table applies when the target exists and LunaPack does not manage
it. This is the case at installation, and when an update adds a target:

| Method                 | Existing unmanaged target                     |
| ---------------------- | --------------------------------------------- |
| `overwrite`            | Stop. Luna changes nothing.                   |
| `fail-if-exists`       | Stop. Luna changes nothing.                   |
| `skip-if-exists`       | Keep the file unchanged and do not manage it. |
| `backup-and-overwrite` | Stop. Luna changes nothing.                   |

With `skip-if-exists`, Luna reports the target as skipped in the file changes,
also in a dry run, and writes no entry for it to `lunapack-lock.yml`. The file
stays the consumer's own: no update overwrites it and uninstall leaves it in
place. If the consumer deletes the file, Luna does not restore it while the
installed pack version stays the same. The next update to another pack version
creates the file and manages it from then on.

`--adopt-existing` lets every copy method take ownership of an unmanaged target
whose content exactly matches the pack content. With `skip-if-exists`, a
differing target is still kept and not managed. With the other methods, a
differing target stops the installation.

The second table applies during an update when the pack already manages the
target and the pack content changed:

| Method                 | Managed target during update                        |
| ---------------------- | --------------------------------------------------- |
| `overwrite`            | Replace the target, including local changes.        |
| `fail-if-exists`       | Stop the update while the target exists.            |
| `skip-if-exists`       | Keep the current content. The target stays managed. |
| `backup-and-overwrite` | Rename the target to a backup, then write the pack. |

A target that another pack or a Luna Link manages always stops the operation
for copy methods.

Merge methods are `lines`, `section`, and `json`. Only merge strategies may
share a target. Prefer `lines` for unique line sets, `section` for
marker-bounded text owned by one pack, and `json` for structured JSON content.
See [Merge content into shared files](merge-managed-content.md) for exact line,
section, JSON, newline, and conflict behavior.

## Inspect and test

```powershell
luna pack list
luna pack validate
```

Then switch to the initialized fixture whose local source contains the pack;
[Create a first pack](../tutorials/first-pack.md) shows that setup.

```powershell
luna install example-documentation-standard@1.0.0 --dry-run
```

Test the selected strategy against an absent target, expected existing content,
and a user-modified target. Confirm update and uninstall behavior before
release.
