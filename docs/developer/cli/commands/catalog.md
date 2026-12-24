# Luna catalog and validation commands

Discover, search, validate, and inspect packs from configured sources.

## Renamed packs

When a pack declares earlier IDs in `replaces`, discovery, search, and shell
completion show only the new pack. No option reveals the replaced releases.
Searching for an earlier ID finds the new pack and labels it with the ID it
replaces. `luna inspect` and `luna validate` accept an earlier ID, report the
redirect, and continue with the new pack.

## `luna discover`

```text
luna discover [options]
```

| Option              | Behavior                                                |
| ------------------- | ------------------------------------------------------- |
| `--versions`, `-v`  | Include available releases.                             |
| `--allow-draft`     | Include directly valid draft releases from Git sources. |
| `--only-composites` | Show only composite packs.                              |
| `--show-all`        | Show both composite and non-composite packs.            |
| `--format <format>` | Select `text` or `json` machine-readable output.        |

Use `luna discover --show-all` or `luna search <term> --show-all` to override
composite-only filtering for one invocation. `--show-all` takes precedence
over `--only-composites` and the corresponding preference. Drafts still require
`--allow-draft`, and dependency-only packs remain hidden.

`--format json` writes one versioned envelope with `command: "discover"` to
standard output. Its `result.packs` array contains `id`, `version`, `name`,
`description`, `tags`, `draft`, `composite`, and `sourceName` for each
release. Unavailable `name` and `description` values are `null`. A renamed release
also has a `replaces` array with its earlier IDs. Progress and diagnostics go to
standard error.

```json
{
  "schemaVersion": 1,
  "command": "discover",
  "result": {
    "packs": [
      {
        "id": "dotnet-gitignore",
        "version": "1.0.0",
        "name": null,
        "description": "Standard .gitignore for .NET repositories.",
        "tags": ["dotnet"],
        "draft": false,
        "composite": false,
        "sourceName": "lunapack"
      }
    ]
  }
}
```

## `luna search`

```text
luna search <term> [options]
```

The search term matches pack metadata and identifiers. It accepts the same
`--versions`, `--allow-draft`, `--only-composites`, `--show-all`, and `--format` options as
discovery. With `--format json`, `result` contains the trimmed `term`, a
`packs` array with the discovery pack fields, and a `links` array with `name`,
`source`, `target`, and `status` for matching configured links.

## `luna validate`

```text
luna validate <pack-reference> [--format text|json]
```

Validate a pack release selected from configured sources. `--format json`
returns the versioned machine-readable diagnostic envelope. When the requested ID
was renamed, `result.rename` contains `oldId`, `newId`, `version`, and
`sourceName`.

For a pack with `replaces`, validation fails when the source still contains a
replaced release, when several packs replace the same release, when renames form
a cycle, or when Git history shows that the earlier ID never had this version.
It warns about versions that are not renamed, missing OCI redirects, and earlier
versions it cannot verify.

## `luna inspect`

```text
luna inspect <pack-reference>
```

Display one selected pack manifest and resolved metadata without modifying
project state.

## Exit behavior

Discovery and search return `0` for success, even when no packs match. Source,
pack, schema, or resolution failures return a nonzero operation result.
