# `luna cache`

Inspect and safely remove Luna-owned cache entries and abandoned temporary
workspaces.

## Syntax

```text
luna cache info [--workspace <directory>]
luna cache clean [--yes] [--workspace <directory>]
luna cache prune --days <N> [--yes] [--workspace <directory>]
```

## Options

| Option                          | Commands                 | Behavior                                                             |
| ------------------------------- | ------------------------ | -------------------------------------------------------------------- |
| `--days <N>`                    | `prune`                  | Select inactive entries at least `N` days old. Must be non-negative. |
| `--yes`                         | `clean`, `prune`         | Confirm deletion without an interactive prompt.                      |
| `--workspace <directory>`, `-w` | `info`, `clean`, `prune` | Select the project used to derive the user cache namespace.          |
| `--log-level <level>`, `-ll`    | All                      | Set output verbosity.                                                |

`--days 0` selects every inactive recognized entry. Omitting `--days` is valid
only with `luna cache clean`.

## Inspect cache use

`luna cache info` reports every documented Luna cache location, including
whether it is absent. Each existing location shows its recognized entry count
and combined size. Each recognized entry shows its path, byte size, age,
provider or identity class, metadata status, and `active`, `inactive`, or
cleanup-selection state. Malformed or unsupported generated entries are
reported as corrupt without printing credential-bearing data.

The command is read-only. It does not create a missing cache directory, resolve
project configuration or user preferences, access credentials, or contact a
configured source.

## Managed locations

| Content                              | Location                                                                                      |
| ------------------------------------ | --------------------------------------------------------------------------------------------- |
| Git link content, Windows            | `%LOCALAPPDATA%\LunaPack\cache\sources\entries`                                               |
| Git link content, Linux              | `$XDG_CACHE_HOME/lunapack/sources/entries` or `~/.cache/lunapack/sources/entries`             |
| Git link content, macOS              | `~/Library/Caches/LunaPack/sources/entries`                                                   |
| Immutable Git pack content           | `<profile>/.lunapack/cache/pack-content/git`                                                  |
| Immutable OCI pack content           | `<profile>/.lunapack/cache/pack-content/oci`                                                  |
| Current project Git catalog metadata | `<profile>/.lunapack/cache/git-sources/<project-sha256>`                                      |
| Legacy project Git catalog metadata  | `<workspace>/.lunapack/git-sources`                                                           |
| Git discovery workspaces             | `<profile>/.lunapack/cache/tmp/git`                                                           |
| Pack and external-source workspaces  | `<profile>/.lunapack/cache/tmp/ops`                                                           |
| Link workspaces                      | `<profile>/.lunapack/cache/tmp/links`                                                         |
| OCI workspaces                       | `<profile>/.lunapack/cache/tmp/oci`                                                           |

Only recognized entry names below those roots are managed. The roots and
unrecognized children remain untouched. Luna never accepts a custom deletion
root from the command line.

Pack-content entries are keyed by provider, credential-free normalized source
identity, exact Git commit or OCI manifest digest, selected pack root, and cache
format. They contain generated, untrusted copies rather than project state. A
provider must resolve remotely before reuse; credentials, trust decisions, and
transport-policy results are never cache keys or cached material. On a hit,
Luna verifies the complete entry and restores an isolated copy, then runs the
normal pack validation, policy, parameter, script, and provenance paths. Corrupt
entries are a miss and can be rebuilt without falling back to an older identity.

## Age and size

An entry's byte size is the sum of its regular files. Its age is measured from
the newest owned file or directory last-write timestamp to the inventory time.
A timestamp later than the current time has age zero.

`clean` selects every inactive recognized entry. `prune` selects only entries
whose age is at least the requested number of days. A live Luna operation holds
an operating-system lease for its entry; cache commands report that entry as
active and do not select it. If a process terminated, its lease no longer
exists, so a later command can reclaim the stale generated workspace.

## Confirmation and cleanup

`clean` and `prune` show the selected entries before deletion. At an interactive
terminal, the prompt defaults to No. In non-interactive use, you must pass
`--yes`; without it, Luna deletes nothing and returns an error.

Cleanup rechecks each selected entry immediately before deletion. A newly active
entry is skipped. Recognized symbolic-link, junction, reparse-point, traversal,
or unrelated content is never followed or deleted.

Removed cache and temporary data is generated. Luna can rebuild it on a later
operation, which can require another download or source query.

## Exit behavior

- `0`: inspection or cleanup completed, including cancellation, an empty
  selection, or active-entry skips.
- `1`: usage is invalid, confirmation is missing in non-interactive mode, or one
  or more required inventory/removal operations failed.

Cleanup continues after an individual entry failure, reports every failure, and
returns `1` after attempting the other independently eligible entries.

## Examples

```powershell
luna cache info
luna cache prune --days 30
luna cache prune --days 30 --yes --workspace ../another-project
luna cache clean --yes
```
