# Luna pack lifecycle commands

Install, preview, update, inspect, and remove installed packs.

## `luna install`

```text
luna install <pack-reference>... [options]
```

Key options include `--dry-run`, `--destination`, `--adopt-existing`,
`--parameter`, `--prompt-parameters`, `--skip-parameters`, `--no-variables`,
`--scripts`, `--skip-instructions`, `--remap-directory`, `--remap-file`,
`--save-remap`, `--accept-sources`, and `--allow-hidden-characters`.

Install resolves and applies each requested pack. `--dry-run` performs planning
without file or state changes for packs and is rejected for links. Script modes
are `prompt`, `run`, and `skip`. Project policy is evaluated before source
approval, script authorization, hook execution, or mutation. With
`policy.enforcement: report`, findings warn and planning continues. With
`block`, planning stops unless the exact finding has an active waiver.

A `--destination` that starts with a dash is rejected, because it is usually a
misplaced option. For a directory with such a name, put `./` before it, as in
`--destination ./-drafts`. See
[pack references and options](../commands.md) for all checks that run before the
first reference is processed.

## `luna update`

```text
luna update [<pack-reference>...] [options]
```

Key options include `--prompt`, `--dry-run`, `--remove-modified`,
`--parameter`, `--scripts`, `--skip-instructions`, remapping options,
`--accept-sources`, and `--allow-hidden-characters`.

Locally modified managed files that are no longer declared are preserved by
default. `--remove-modified` deletes them explicitly.

## `luna uninstall`

```text
luna uninstall <pack-reference>... [options]
```

Key options include `--dry-run`, `--parameter`, `--no-variables`,
`--skip-variable`, `--scripts`, and `--skip-instructions`.

Uninstall removes unchanged managed files owned only by the selected packs. It
fails without changes when one of these files was modified. `--dry-run` shows the
packs and files that would be removed without changing files or state, and is
rejected for links. Lifecycle hooks come from the exact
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
scripts. Required parameters, hidden Unicode findings, external source approval,
resource limits, conflicts, project policy, and trust policies can stop planning before
mutation.
