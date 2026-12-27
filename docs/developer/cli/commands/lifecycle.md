# Luna pack lifecycle commands

Install, preview, update, inspect, and remove installed packs.

## `luna install`

```text
luna install <pack-reference>... [options]
```

Key options include `--dry-run`, `--format`, `--destination`,
`--adopt-existing`, `--parameter`, `--prompt-parameters`,
`--skip-parameters`, `--no-variables`, `--scripts`, `--skip-instructions`,
`--remap-directory`, `--remap-file`, `--save-remap`, `--accept-sources`, and
`--allow-hidden-characters`.

Install resolves and applies each requested pack. `--dry-run` performs planning
without file or state changes for packs and is rejected for links. Script modes
are `prompt`, `run`, and `skip`. Project policy is evaluated before source
approval, script authorization, hook execution, or mutation. With
`policy.enforcement: report`, findings warn and planning continues. With
`block`, planning stops unless the exact finding has an active waiver.

If a pack is already installed as a dependency, `luna install <pack-id>` adds
it as a requested pack in `lunapack.yml` at its locked release. The release
must still be available from its recorded source and directly installable.
`--dry-run` previews the addition. Luna leaves the lock, managed files, and
local edits untouched and runs no hooks. An explicit version or destination
must match the lock. Omit adoption, parameter, variable, and remapping options
when promoting; change those settings separately if needed.

A `--destination` that starts with a dash is rejected, because it is usually a
misplaced option. For a directory with such a name, put `./` before it, as in
`--destination ./-drafts`. See
[pack references and options](../commands.md) for all checks that run before the
first reference is processed.

## `luna update`

```text
luna update [<pack-reference>...] [options]
```

Key options include `--prompt`, `--dry-run`, `--format`, `--remove-modified`,
`--parameter`, `--scripts`, `--skip-instructions`, remapping options,
`--accept-sources`, and `--allow-hidden-characters`.

Locally modified managed files that are no longer declared are preserved by
default. `--remove-modified` deletes them explicitly.

An update that needs a new or changed external source requires approval, as an
install does. Without an interactive terminal, it fails unless you pass
`--accept-sources`. See
[Approve pack-defined external sources](../../advanced/approve-external-sources.md).

## `luna uninstall`

```text
luna uninstall <pack-reference>... [options]
```

Uninstall previews were added after v1.13.0. Do not pass `--dry-run` or
`--format` to `uninstall` on v1.13.0: Luna can start removing a pack before
reporting the unsupported argument as an error.

Key options include `--dry-run`, `--format`, `--parameter`, `--no-variables`,
`--skip-variable`, `--scripts`, and `--skip-instructions`.

Uninstall removes unchanged managed files owned only by the selected packs. It
fails without changes when one of these files was modified. A pack that another
installed pack requires stays installed, and only its entry in `lunapack.yml` is
removed. `--dry-run` shows the packs and files that would be removed without
changing files or state, and is rejected for links. Lifecycle hooks come from the exact
installed release, not a newer source release. Project policy is evaluated
before accessing an installed source for hook planning or resolving the
selected script mode. Choose a permitted `--scripts skip` mode when the project
policy allows cleanup without scripts.

## `luna outdated`

```text
luna outdated [options]
```

| Option              | Behavior                                         |
| ------------------- | ------------------------------------------------ |
| `--offline`         | Compare cached metadata without remote checks.   |
| `--format <format>` | Select `text` or `json` machine-readable output. |

Renamed packs appear as `old@1.0.0 -> new@1.0.0`, even without a newer version. In
JSON, a renamed update has `renamedFrom` with the earlier ID, and `result.renames`
lists each rename with `oldId`, `newId`, `version`, and `sourceName`. Both fields
are omitted when no pack was renamed.

## Preview and failure behavior

Dry runs do not write files or project state and do not execute lifecycle
scripts. Missing required parameters, hidden Unicode findings, unavailable
sources, resource limits, file conflicts, and blocking project policy can reject
a preview. A preview also fails when the resulting `lunapack.yml` or
`lunapack-lock.yml` exceeds a resource limit or otherwise cannot be saved.
Approval to add a new external source is required when you apply the change.

## Read a plan as JSON

This contract is newer than the published v1.13.0 release. That release does
not support `--format` on lifecycle commands and may treat it as a pack
reference. Check your installed version and help first.

`luna install`, `luna update`, and `luna uninstall` accept `--format json`
together with `--dry-run`. A script can then check what the command would do
before it runs it:

```powershell
luna update engineering-standards --dry-run --format json
```

Text and JSON show the same plan. A preview runs no hook and changes no project
file or state. Standard output contains exactly one JSON document, also when the
plan is rejected. Messages for people go to standard error.

This plan updates a file that was edited in the project, creates another file,
and contains a script that needs confirmation:

```json
{
  "schemaVersion": 1,
  "command": "update",
  "result": {
    "mode": "dry-run",
    "outcome": "planned",
    "complete": true,
    "packs": [
      {
        "id": "engineering-standards",
        "previousId": null,
        "change": "update",
        "fromVersion": "1.0.0",
        "toVersion": "1.1.0",
        "direct": true
      }
    ],
    "remappings": [],
    "files": [
      {
        "targetPath": ".editorconfig",
        "previousTargetPath": null,
        "owner": {
          "kind": "pack",
          "name": "engineering-standards",
          "version": "1.1.0"
        },
        "action": "overwrite",
        "localModification": "overwritten",
        "backupPath": null
      },
      {
        "targetPath": "docs/review.md",
        "previousTargetPath": null,
        "owner": {
          "kind": "pack",
          "name": "engineering-standards",
          "version": "1.1.0"
        },
        "action": "create",
        "localModification": "none",
        "backupPath": null
      }
    ],
    "sources": [],
    "policy": { "enforcement": null, "complete": true },
    "hooks": [
      {
        "packId": "engineering-standards",
        "version": "1.1.0",
        "event": "post-update",
        "position": 1,
        "type": "script",
        "disposition": "confirmation-required",
        "condition": null
      }
    ]
  },
  "findings": [],
  "summary": {
    "totalFindings": 0,
    "bySeverity": { "info": 0, "warning": 0, "error": 0 }
  }
}
```

### Outcomes and exit codes

Exit codes are the same as for a text preview. Check `outcome` too, because a
`partial` plan also returns `0`:

| `outcome`  | Exit code | Meaning                                                                                         |
| ---------- | --------- | ----------------------------------------------------------------------------------------------- |
| `planned`  | `0`       | The plan is complete. It can be empty, for example when nothing needs an update.                |
| `partial`  | `0`       | The plan is valid, but the result of a hook condition or the uninstall hooks are not known yet. |
| `rejected` | `1`       | The command would refuse to run. The result contains what was determined before.                |
| No result  | `1`       | The command line is invalid or the project state cannot be read. `result` is `null`.            |

`complete` is `true` only for `planned`. It does not mean that the command runs
without questions. Check these entries before you run it in a script:

- For a source with `change: "add"`, approve it at the real command's prompt or
  pass `--accept-sources` to the real command.
- A source with `change: "switch"` can only be confirmed in a terminal.
  `--accept-sources` does not confirm it, and without a terminal the update
  fails. The plan then has the finding `plan.source.switch-confirmation-required`.
- A `confirmation-required` hook needs `--scripts run` or an answer. Without a
  terminal, the command skips the script and continues.

### Plan fields

Arrays are present when they are empty, and unavailable values are `null`.

| Field        | Content                                                                                                                                                                                                                   |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `packs`      | Packs installed, promoted, or removed. Updates list all installed packs. `direct` marks a pack named in `lunapack.yml`, for an uninstall before the change. `previousId` is the ID before a rename.                       |
| `remappings` | Targets that are written to another path, with the `origin` of the remapping. `targetPath` is `null` for an ignored target.                                                                                               |
| `files`      | Managed files with their owner and action. `owner` is `null` for an existing file that stays unmanaged. `previousTargetPath` is set when a file moves, and `backupPath` when a backup is written.                         |
| `sources`    | External Git sources that packs of the plan use, add, or no longer need, and a switch of the source that provides a pack. Other configured sources are not listed. `packId` and `previousName` are only set for a switch. |
| `policy`     | `enforcement` is `report`, `block`, or `null` without a policy. `complete` is `false` when planning stopped before all sources were checked.                                                                              |
| `hooks`      | Lifecycle hooks and how the command would handle them. `position` is the place of the hook in the manifest. `position` and `type` are `null` for a suppressed event.                                                      |

The fields use these values. A later release can add values, so treat an unknown
value as unsupported:

| Field                                    | Values                                                                                                                            |
| ---------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------- |
| `packs[].change`                         | `install`, `promote`, `update`, `rename`, `remove`, `keep-as-dependency`, `unchanged`                                             |
| `remappings[].origin`                    | `command`, `pack`, `project`, `composite`, `lock`                                                                                 |
| `files[].action` of an install or update | `create`, `overwrite`, `backup-and-overwrite`, `merge-json`, `merge-lines`, `merge-section`, `skip`, `keep`, `delete`, `preserve` |
| `files[].action` of an uninstall         | `delete`, `remove-section`, `retain`, `forget`                                                                                    |
| `files[].localModification`              | `none`, `overwritten`, `deleted`, `merged`, `backed-up`, `preserved`                                                              |
| `files[].owner.kind`                     | `pack`                                                                                                                            |
| `sources[].type`                         | `local`, `git`, `oci`                                                                                                             |
| `sources[].change`                       | `add`, `unchanged`, `switch`, `unused`                                                                                            |
| `hooks[].event`                          | `pre-install`, `post-install`, `pre-update`, `post-update`, `pre-uninstall`, `post-uninstall`                                     |
| `hooks[].type`                           | `script`, `instruction`                                                                                                           |
| `hooks[].disposition`                    | `blocked`, `skipped`, `allowed`, `confirmation-required`, `shown`, `suppressed`                                                   |
| `hooks[].condition`                      | `null`, `met`, `not-met`, `runtime-dependent`                                                                                     |

Some values need an explanation:

- `localModification` says what happens to content that LunaPack did not write.
  `overwritten` and `deleted` mean that this content is lost.
- `keep` leaves a file alone that was edited in the project and did not change in
  the pack. `preserve` leaves an edited file in place that the pack no longer
  contains. `skip` leaves an existing target as it is.
- `retain` leaves a file in place because another pack uses it or because its
  content was merged. `forget` removes the record of a file that no longer exists.
- When an update plans files, it lists a merge unless the merged file contains
  only the content of that pack and this content did not change. The merged file
  can therefore stay the same.
- `promote` means that an install adds an existing dependency to `lunapack.yml`
  as a requested pack. Both versions are the locked version, `direct` is `true`,
  and there are no file, remapping, source, or hook changes.
- `keep-as-dependency` means that an uninstall removes the pack from
  `lunapack.yml`, but the pack and its files stay because another pack requires
  it.
- An `unused` source stays configured after an uninstall.
- `approvalRequired` says whether the real command needs approval. It stays
  `true` with `--accept-sources`. `hooks[].disposition` reflects `--scripts`.
- For a `switch`, `name` is the new source, `previousName` the current one, and
  `packId` the pack that changes its source.

`hooks[].condition` only describes conditions that use the state of scripts:

- A hook whose condition uses only parameters is evaluated during planning. If the
  condition is false, the hook is not listed, so `position` can have gaps. If it
  is true, the hook is listed with `condition: null`, like a hook without a
  condition.
- `met` and `not-met` are the result of a condition that uses `scriptsSkipped()`.
  A `not-met` hook does not run, whatever its `disposition` says. The command can
  still ask for the confirmation of such a script, because it asks before it
  evaluates the condition.
- `runtime-dependent` means that the condition uses the result of an earlier
  script. The plan is then `partial`.

Packs are ordered by ID, remappings by pack and declared target, files by target
and owner, sources by name, and hooks by execution order. All comparisons are
ordinal.

### Findings of a plan

Policy findings come first. A rejected plan then has one `blocking` finding for the
decision that stopped it. When policy blocks the plan, the `blocking` policy
findings are the reason and no other finding is added. Warnings about a source
switch or unavailable hooks come last.

```json
{
  "code": "plan.conflict.unmanaged-target",
  "severity": "error",
  "subject": {
    "kind": "file",
    "id": "docs/review.md",
    "path": "docs/review.md"
  },
  "message": "The target exists and is not managed by LunaPack.",
  "disposition": "blocking"
}
```

| Code                                       | Reason                                                                                  |
| ------------------------------------------ | --------------------------------------------------------------------------------------- |
| `plan.conflict.unmanaged-target`           | A target exists and is not managed by LunaPack.                                         |
| `plan.conflict.modified-target`            | A target that an uninstall would remove was modified.                                   |
| `plan.conflict.owned-target`               | Another pack or link manages the target. `origin` names it.                             |
| `plan.conflict.target-exists`              | The target exists and its strategy does not replace it.                                 |
| `plan.conflict.merge-failed`               | The pack content cannot be merged into the target.                                      |
| `plan.source.identifier-conflict`          | The name of a new external source is already in use.                                    |
| `plan.source.drift`                        | A configured source does not match the lock file.                                       |
| `plan.source.switch-confirmation-required` | Warning. A pack changes its source, which only an answer in a terminal confirms.        |
| `plan.pack.already-installed`              | The pack is already installed.                                                          |
| `plan.pack.not-installed`                  | The pack is not installed.                                                              |
| `plan.pack.version-conflict`               | Another version of a pack is installed.                                                 |
| `plan.pack.unavailable`                    | No configured source has the pack, or a pack that it requires.                          |
| `plan.pack.not-directly-installable`       | The pack can only be installed through a pack that requires it.                         |
| `plan.parameter.required`                  | A required parameter has no value.                                                      |
| `plan.content.hidden-characters`           | Content contains hidden characters that were not allowed.                               |
| `plan.state.invalid`                       | The resulting project state cannot be saved, for example because of a resource limit.   |
| `plan.policy.<rule>`                       | A project policy rule matches. `disposition` is `blocking`, `report-only`, or `waived`. |
| `plan.hooks.unavailable`                   | Warning. The installed release cannot be loaded, so its uninstall hooks would not run.  |
| `plan.rejected`                            | Any other reason. Standard error has the details.                                       |

`message` is a fixed text for each code. The `subject.kind` is `file`, `source`,
`pack`, `parameter`, `policy-origin`, `policy-subject`, or `workspace`. The
subject of a source switch also has a `packId`.

A policy finding for a source has the kind `policy-origin`. Its `id` names the
affected source, pack, or link, for example `source engineering`, because the value
that a waiver uses contains the location of the source. Do not compare it with the
`policy-subject` of `luna audit --strict`, and do not copy it into a waiver. Only a
finding for the script mode has the kind `policy-subject` with the waiver value.

### Limits of JSON plans

- `--format json` without `--dry-run` is rejected. It never applies a change.
- One document describes one operation. Name at most one pack. `luna update`
  without a pack plans all updates together. Text previews accept several packs.
- Only the first conflict is reported. Solve it and run the preview again.
- A plan contains only the changes that the command would make. When an update
  has nothing newer to apply, it does not look at the installed files. An edited or
  deleted managed file then gives an empty `files`. Use
  `luna audit --strict` to find such files.
- Links have no preview. A plan for a link is rejected with `result: null`.
- JSON mode asks no questions about parameters or sources. Pass values with
  `--parameter`. `--prompt` and `--prompt-parameters` are rejected. Git and OCI
  credential helpers can still ask, so configure them before.
- Planning reads the configured sources and can use the network. It can write to
  the package cache in the user profile.
- The output omits source locations, absolute paths, parameter values, hook
  commands, digests, and file contents. Pack IDs, source names, and file paths
  can still be sensitive. Standard error can contain more details.
- Files, sources, and settings can change after the preview. The real command
  plans again. It can also fail later, for example in a script or when a file
  cannot be written.
- Install and update previews can fetch a new external source into a temporary
  folder to plan file changes. They remove the folder before returning and never
  ask for or record source approval. A complete preview returns `planned` and
  exit code `0`, with `approvalRequired: true` for the new source even if you
  pass `--accept-sources` to the preview.
- Earlier LunaPack versions reject `--format` for these commands.

Within schema version 1, new fields, enum values, and finding codes are
compatible. See
[machine-readable command output](../commands.md#machine-readable-command-output)
for the rules that all commands share.
