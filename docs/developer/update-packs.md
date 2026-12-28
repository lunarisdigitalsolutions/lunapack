# Update packs

Check whether an installed root pack has a newer release, then preview the
update before applying it.

After applying one or more updates, Luna recommends auditing resolved state and
checking again for outdated roots. A dry run shows only planned changes.

```powershell
luna outdated
luna outdated --offline
luna update dotnet-project --dry-run
luna update dotnet-project
```

Run `luna update --dry-run` to plan updates for every installed root. Use
`luna update --prompt` when selecting which available updates to apply.
This option requires an interactive terminal, including with `--dry-run`; it
fails before checking for updates when standard input is redirected.
Dry runs ask for every configurable pack parameter before planning. Add
`--skip-parameters` for a noninteractive preview. Luna still resolves declared
defaults, variables, composite bindings, and explicit `--parameter` values; an
unresolved required or active `requiredWhen` parameter fails preflight. Pass
`--prompt-parameters` on a real update to answer optional parameters as well;
each prompt offers its declared default.

Repeat `--parameter <name>=<value>` to override values during an update. Update
reserves `-p` for selecting updates, so parameter inputs have no short alias.
Use `--no-variables` to disable project variables or repeat
`--skip-variable <name>` to ignore selected variables.

For one named root, `--remap-directory` and `--remap-file` relocate matching
managed targets. Add `--save-remap` to store those mappings on the root's
`lunapack.yml` entry. Remapping requires exactly one pack reference, and
`--save-remap` requires a provided mapping. Updates keep the installed
destination and ownership; destination and adoption options remain install-only.

Dry runs group source changes, managed-file actions, and lifecycle actions
under labeled sections with ASCII action markers. A successful update lists
managed-file changes by default. Pass `--no-file-change-output` to suppress
that success list without hiding preservation warnings or the dry-run plan.
When the selected pack ID and version exist in multiple configured sources,
both forms identify the chosen source by name and type.

## Directly installable update roots

`luna outdated` and update commands select only directly installable releases
for requested root packs. A newer release marked `directInstallable: false` is
not offered as a root update; an older eligible release remains selectable.
An explicitly requested dependency-only version fails. Composite dependencies
are still resolved from the full catalog, even when they are not directly
installable. See the
[manifest reference](packs/reference/manifest.md#direct-installability).

If the installed release of a requested pack has become dependency-only, it does
not block updates to other packs. This applies to `luna update <pack-id>`,
`luna update`, and `luna update --prompt`. When Luna applies or previews an
update, it warns and keeps the dependency-only pack at its locked version and
source. A newer directly installable release is still offered as an update. Run
`luna uninstall <pack-id>` if you no longer want to request that pack directly.
The update still fails if the locked release is unavailable or conflicts with an
updated pack.

## Update renamed packs

An author can give a pack a new ID. `luna outdated` shows the rename, and
`luna update` applies it even when no newer version is available:

```powershell
luna outdated
luna update --dry-run
luna update
```

Luna replaces the earlier ID in `lunapack.yml` and `lunapack-lock.yml`, including
references from composite packs. Version pins, destinations, remaps, and script
trust move to the new ID. Unchanged files are not rewritten, and your local edits
keep their normal protection. A rename without a version change runs no lifecycle
hooks; a rename with a later version runs update hooks only.

`luna install` also applies renames of packs that are already installed. You can
use the earlier ID in commands, and Luna shows which pack replaced it.
`luna outdated`, `luna inspect`, `luna validate`, and dry runs report the rename
without changing files. `luna audit` does not contact sources, so it shows the
installed ID.

Applying any update also applies all available renames. With
`luna update --prompt`, declining every update changes nothing. After you confirm
at least one update, Luna also applies and reports the renames you declined,
because the earlier IDs may no longer be available.

An earlier ID with a version, such as `luna update old@1.0.0`, refers to the new
pack only if that version was renamed. Use the new ID for other versions.

The update stops without changes when:

- the latest version of the earlier ID was renamed, but the installed version has
  no matching version under the new ID
- both IDs are installed with different versions, destinations, or remaps
- a Luna Link already uses the new ID
- the new pack is not [directly installable](packs/reference/manifest.md#direct-installability),
  but the project requests it directly
- the locked OCI release of the earlier ID was changed in the registry

## Understand version intent

An update without an explicit version selects the latest available release and
makes that root float for future updates by removing its requested `version`
from `lunapack.yml`. This also happens to roots selected for a newer release by
update-all or `--prompt`. Roots with no available version change keep their
existing request.

Use an exact reference when the project should remain pinned:

```powershell
luna update dotnet-project@1.0.0
```

The explicit version is persisted in `lunapack.yml`. Both forms still record
the exact resolved release in `lunapack-lock.yml`.

## Understand file decisions

LunaPack recomputes the selected-root graph and updates project files and lock
state together. For an already owned target, Luna first compares newly rendered
pack content with the previous locked digest. When they match, update plans no
file action even if the current target was edited locally. The edit remains
visible through `luna audit`; update does not provide a force-reconcile option.

When desired pack content changes, the declared strategy applies to current
target content. Copy strategies may replace, back up, retain, or reject it,
while merge strategies combine it according to their method. Review the dry
run instead of assuming local edits are preserved.

Luna screens final text selected for creation or replacement after merge
planning, before lifecycle hooks or project changes. Unicode bidi controls and
U+200B block update unless you review the output and add
`--allow-hidden-characters`. Other format characters remain warnings. The
override does not suppress retained diagnostics or omission summaries. NUL or
invalid UTF-8 bytes do not block alone, but recoverable hidden controls do.

When a new pack version stops declaring an owned target, update compares the
current bytes with every prior lock-file digest for that effective path. An
unchanged target is deleted. A modified target is preserved by default, reported
as a warning, and omitted from the next lock file, so LunaPack no longer owns
it. A missing target simply loses its stale lock ownership. If another remaining
owner still manages the same target, update retains it.

Use `--dry-run` to review preserved and deleted paths. Pass `--remove-modified`
only when you intentionally want modified obsolete targets deleted. The option
applies to pack updates only; it does not affect link updates or override
strategies for targets still declared by the new graph. Luna rechecks the
planned bytes immediately before deletion and aborts the transaction if a
target changed after planning. A project `@ignore` remapping also preserves a
target while dropping ownership when that is the intended migration.

`backup-and-overwrite` moves the current target to the first unused sibling
name `<target>.1`, `<target>.2`, and so on, then writes new content. Existing
number gaps are reused. Backups are not managed in the lock file and Luna does
not expire or remove them.

Symbolic external refs are refreshed even when the pack version is unchanged.
Only changed selected paths or hashes produce an update; unrelated upstream
commits do not. Removed external requirements release lock consumers but leave
workspace sources configured. `--offline` avoids remote ref checks and reports
that freshness could not be confirmed from remote state.

Ordinary updates are pinned to their lock-record source identity. An explicit
version available only from another source is shown in dry-run output and
requires confirmation before the update runs.

Packs may run scripts or show instructions during updates. See
[Lifecycle hooks](lifecycle-hooks.md) before changing hook behavior or trust.
Persistent denial cannot be bypassed with `--scripts run`; updates warn before
mutation and continue without denied scripts.

Use [Audit ownership and recover drift](advanced/audit-and-recover.md) when
source configuration or installed targets no longer match expected state.
