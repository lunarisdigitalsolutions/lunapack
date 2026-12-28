# Command reference

`luna` manages versioned packs in the selected workspace. Without
`--workspace`, the workspace is the process working directory. Use
`--workspace <directory>` or `-w <directory>` with any command to select a
different directory; relative paths resolve from the process working directory.
Running `luna` without a subcommand first displays root command help, then
summarizes configured sources and installed root packs and recommends the next
commands for the current workspace stage.

## Command pages

| Page                                   | Commands                                                         |
| -------------------------------------- | ---------------------------------------------------------------- |
| [Initialize](commands/init.md)         | `luna init`                                                      |
| [Configuration](commands/config.md)    | `luna config`                                                    |
| [Doctor](commands/doctor.md)           | `luna doctor`                                                    |
| [Cache](commands/cache.md)             | `luna cache info`, `luna cache clean`, `luna cache prune`        |
| [Sources](commands/sources.md)         | `luna sources`                                                   |
| [Trust](commands/trust.md)             | `luna trust`                                                     |
| [Variables](commands/variables.md)     | `luna variables`                                                 |
| [Remaps](commands/remap.md)            | `luna remap`                                                     |
| [Catalog](commands/catalog.md)         | `luna discover`, `luna search`, `luna validate`, `luna inspect`  |
| [Pack authoring](commands/pack.md)     | `luna pack`                                                      |
| [Publish](commands/publish.md)         | `luna publish`                                                   |
| [Lifecycle](commands/lifecycle.md)     | `luna install`, `luna uninstall`, `luna update`, `luna outdated` |
| [Move](commands/mv.md)                 | `luna mv`                                                        |
| [Links](commands/links.md)             | `luna links`                                                     |
| [Audit](commands/audit.md)             | `luna audit`                                                     |
| [Export a patch](#export-patch)        | `luna export-patch [<pack-id>]`                                  |
| [SBOM](commands/sbom.md)               | `luna sbom`                                                      |
| [Hook history](commands/hooks.md)      | `luna hooks history`                                             |
| [Completions](commands/completions.md) | `luna completions`                                               |

The cache commands include project Git catalog metadata, immutable Git and OCI
pack content, Git link content, and abandoned operation workspaces. Pack-content
reuse still requires successful online Git commit or OCI manifest resolution;
cache entries never replace source freshness, credentials, trust, or policy.

## Global Options

| Option                          | Default           | Behavior                                                   |
| ------------------------------- | ----------------- | ---------------------------------------------------------- |
| `--workspace <directory>`, `-w` | Current directory | Selects the project directory.                             |
| `--log-level <level>`, `-ll`    | `info`            | Accepts `verbose`, `debug`, `info`, `warning`, or `error`. |
| `--suppress-next-steps`         | `false`           | Suppresses contextual next-step recommendations.           |
| `--help`, `-h`, `-?`            | Not applicable    | Shows command help and returns success.                    |
| `--version`                     | Not applicable    | Shows the Luna version and returns success.                |

## Enable Tab Completion

`luna completions script [<shell>]` generates Luna's native Tab-completion
registration. Supported shell values are `bash`, `fish`, `nushell`, `pwsh`, and
`zsh`. When omitted, Luna selects PowerShell on Windows or infers the shell from
`SHELL` on other platforms. Add the command for your shell to its profile:

Use `luna completions script [<shell>] --install` to install the generated
script. Luna prints the script and destination, then asks for confirmation.
The default response is No. After confirmation, Luna creates the destination
directory when needed and appends the script unless it is already present.

| Shell      | Installation destination                                                                                                              |
| ---------- | ------------------------------------------------------------------------------------------------------------------------------------- |
| Bash       | `~/.bashrc`                                                                                                                           |
| Fish       | `~/.config/fish/conf.d/luna-completions.fish`                                                                                         |
| Nushell    | Platform data directory under `nushell/vendor/autoload/luna-completions.nu`; see below                                                |
| PowerShell | `Documents/PowerShell/Microsoft.PowerShell_profile.ps1` on Windows; `~/.config/powershell/Microsoft.PowerShell_profile.ps1` elsewhere |
| Zsh        | `~/.zshrc`                                                                                                                            |

Nushell uses `%APPDATA%` on Windows. On other platforms it uses
`XDG_DATA_HOME` when set to an absolute path. It ignores empty or relative
values and defaults to `~/Library/Application Support` on macOS or
`~/.local/share` elsewhere.

### Bash

```bash
eval "$(luna completions script bash)"
```

### Fish

```fish
luna completions script fish | source
```

### Nushell

```nu
mkdir ($nu.data-dir | path join "vendor/autoload")
luna completions script nushell | save --force ($nu.data-dir | path join "vendor/autoload/luna-completions.nu")
```

### PowerShell

```powershell
luna completions script pwsh | Out-String | Invoke-Expression
```

### Zsh

```zsh
eval "$(luna completions script zsh)"
```

Start a new shell after updating the profile. No external completion tool is
required. Windows Command Prompt does not support Luna completion.

After setup, press Tab to complete commands and options. Luna also suggests
available pack IDs for install, inspect, validate, and pack-trust commands;
installed pack and link IDs for update and uninstall; configured source, link,
and variable IDs where those values are accepted; lifecycle script modes; and
log levels. For example, `luna install dotnet<Tab>` lists matching available
packs. Contextual suggestions use the workspace selected by `--workspace` or
`-w`. Git-backed pack suggestions use the latest cached catalog and do not
contact the remote during completion.

Completion is cursor-aware. Commands that accept a value return value
suggestions even when the shell strips trailing whitespace or reports a cursor
position beyond the rendered command line. Command containers return no value
suggestions until an argument-taking command or option is selected.

## Diagnose The Environment

`luna doctor` checks the selected workspace without repairing or initializing
it. Each result is `PASS`, `FAIL`, or `INFO` and includes remediation when an
action can resolve the problem. The default checks are local: Git availability,
native credential-store support, project and lock state, user settings,
source-ignore state, and existing profile/cache directories. Luna never creates
missing profile or cache directories during these checks. It may create and
immediately remove one unique empty probe file in each existing profile/cache
directory to verify write access.

Use `luna doctor --network` to opt in to configured Git and OCI source checks.
Local and locally ignored sources are not contacted. Each source has a
five-second budget, and the complete network phase stops after 20 seconds.
Git probes use an isolated command configuration with no terminal or
credential-helper prompt, inherited header, or unqualified SSH helper. If a
pack is already locked to an OCI source, the probe checks that configured
repository; otherwise it checks the registry endpoint. OCI probes never
prompt, save, or remove credentials and do not follow redirects. Windows can
safely read an existing source-bound registry credential for the probe. On
macOS and Linux, Luna does not open the native credential store for doctor;
anonymous access and an existing noninteractive Azure identity remain
available.

The command exits non-zero only when a reported failure blocks an operation
configured for the selected project. An unavailable prerequisite that no
configured operation needs is informational. Authentication that was
deliberately not attempted, such as a private Git HTTPS source requiring a
credential helper, is also informational rather than a false blocking failure.
Project configuration, lock state, user settings, source-ignore state, and
credentials remain unchanged.

```powershell
luna doctor
luna doctor --network --workspace ../another-project
```

## Project And Sources

- `luna init`: Creates version-1 `lunapack.yml` and `lunapack-lock.yml` with
  only their schema-required properties, without creating or modifying
  `.gitignore`.
- `luna config set <key> <value>`, `luna config list`, and
  `luna config remove <key>`: Manage Boolean CLI preferences and typed resource
  limits. Each operation accepts `--project` (`--local` alias),
  `--user-project`, or `--global`; scope defaults to global. `remove` fails
  when the selected scope has no value for that key. See
  [Configuration](configuration.md#cli-preferences) for supported keys,
  ceilings, and precedence.
- `luna variables list`: Lists configured project variables in a table.
- `luna variables set <name> <value>`: Sets a string project variable. Names
  must start with a letter or underscore and may contain letters, digits, and
  underscores.
- `luna variables rm <name>`: Removes a configured project variable.
- `luna remap list`: Lists global managed-file target remappings.
- `luna remap set <directory|file> <target> <new-target>`: Creates or replaces
  one global managed-file target remapping.
- `luna remap rm <directory|file> <target>`: Removes one global managed-file
  target remapping.
- `luna sources add local <name> <path>`: Registers an existing project-relative
  directory of packs.
- `luna sources add git <name> <repository-url>`: Registers a Git pack source. `--ref`
  or `-r` selects a branch or commit and resolves a short branch or tag name to
  its complete ref through `git ls-remote`; `--path` or `-p` limits discovery to
  a repository-relative directory. Rejects a repository URL that canonicalizes
  to an already-configured source.
- `luna sources add github <name> <organization/repository>`: Registers a GitHub
  repository as a Git pack source. LunaPack stores its HTTPS Git URL; `--ref`
  (`-r`) is required and resolved the same way as `git`; `--path` (`-p`)
  matches `git`.
- `luna sources add oci <name> <registry-url>`: Registers an HTTPS OCI registry
  source without connecting to it. `--path` (`-p`) selects a repository prefix;
  a safe path embedded in the URL is accepted. `--username` stores a non-secret
  username for later authentication. See [Add an OCI registry source](../sources.md#add-an-oci-registry-source).
- `luna sources list`: Lists configured local, Git, and OCI sources and marks
  sources ignored in the user-local source-ignore sidecar.
- `luna sources ignore <name>`: Ignores one configured source for this project
  and user. This does not change shared project configuration or revoke trust.
- `luna sources unignore <name>`: Restores one locally ignored source.
- `luna sources rename <current-id> <new-id>`: Renames a configured source,
  atomically updating trust and lock-file references bound to its previous
  name.
- `luna sources rm <name>` (alias `remove`): Removes one configured source and
  project trust bound to its name. Refuses to remove a source while an
  installed pack, or its external content, still depends on that source name.
  Installed pack records, lock provenance, and managed files remain.
- `luna trust source <name>...`: Grants lifecycle-script trust to configured
  sources.
- `luna trust pack <id>... --source <name>`: Grants trust only to selected pack
  IDs from one configured source.
- `luna trust list`: Lists persisted trust.
- `luna trust scripts deny`: Denies every lifecycle script in the selected
  scope without confirmation.
- `luna trust scripts reset`: Removes denial from the selected scope after
  interactive confirmation; retained grants are not removed.
- `luna trust revoke source <name>...`: Revokes source trust.
- `luna trust revoke pack <id>... --source <name>`: Revokes pack trust from one
  configured source.

Trust commands accept mutually exclusive `--project` and `--global` scopes.
`--project` writes portable project configuration; `--global` applies to the
current user across projects. Omitting both uses local-user settings for this
project. Pack trust and pack-trust revocation require `--source` or `-s`. See
[Scripts and trust](trust-and-scripts.md) before granting trust.

## Luna Links

- `luna links add <name> --source <name> --include <selector>`: Adds a
  project-owned source selection. `--source` accepts `-s`. Repeat `--include`
  (`-i`) and `--exclude` (`-e`); use `--path`, `--target` (`-t`), `--ref`,
  `--strip-prefix`, `--flatten`, `--install`, or `--force` as needed.
- `luna links list`: Lists configured links and installation status.
- `luna links show <name>`: Shows selectors, resolved Git evidence, selected
  file count, and local modification count.
- `luna links rm <name>`: Removes an uninstalled definition.
- `luna links rm <name> --force`: Removes definition and ownership, deletes
  unchanged targets, and preserves modified targets.

`luna install`, named `luna update`, `luna uninstall`, `luna outdated`, and
`luna audit` operate on links as well as packs. See
[Manage Luna Links](../manage-links.md) and the
[Luna Links reference](links.md).

Link source enumeration, selected content, and cumulative snapshot bytes use
the project's effective resource limits. Luna streams local and Git link
snapshots so a rejected file is not retained as an in-memory array.

## Catalog

- `luna discover [--only-composites|--show-all] [--format text|json]`: Lists the latest
  directly installable release of each pack. Raw packs have no `packs`
  references; composite packs have one or more. Both types appear by default.
- `luna search <term> [--only-composites|--show-all] [--format text|json]`: Lists matching directly
  installable packs and configured links. Pack results include their latest
  eligible releases; link results include source, target, and installation
  status. Both raw and composite packs appear by default.
- `luna validate <pack-reference> [--format text|json]`: Validates the selected
  release from configured local, Git, or OCI sources, or the latest release
  when version is omitted. JSON reports a Boolean `valid` result.
  Direct references can select draft and dependency-only packs even though
  discovery and search hide those packs by default.
- `luna inspect <pack-reference>`: Shows the selected pack's identity,
  description, license, author, direct-installability state, parameters, and
  referenced packs. OCI lock provenance includes the registry, repository,
  version tag, and verified digests.

## Pack Authoring

- `luna pack`: Recommends `luna pack init` when the current directory has no
  `pack.yml`; otherwise recommends viewing, editing, and validating the local
  manifest.
- `luna pack init --id <id> --author <author> --license <license> [--version <version>]`:
  Creates local `pack.yml`; version defaults to `1.0.0`. Missing required
  values prompt only in an interactive terminal. The license prompt defaults
  to `MIT`, so Enter accepts it. Initial output contains only author, ID,
  license, and version. Invalid prompted pack IDs display their error
  immediately and prompt again before collecting remaining values.
- `luna pack add file|directory|glob <path>`: Adds managed content.
  `--source`, repeatable `--exclude`, `--flatten`, `--target` (`-t`),
  `--strategy <type>:<method>` (`-s`), `--template`, and `--condition` (`-c`)
  configure the selector. Add `--template-format json` with `--template`
  to require valid JSON output. Globs require a target when none can be inferred.
- `luna pack add hook script command <event> <command> [<arguments>...]`: Appends
  a direct executable hook. Use `--description` to explain its purpose.
- `luna pack add hook script file <event> <file> <runner> [<arguments>...]`:
  Appends a packed-file executable hook. Both script forms accept
  `--description` (`-d`).
- `luna pack add hook instruction <event> <file>`: Appends a Markdown
  instruction hook. Use `--templating` to render it with Scriban. Every hook
  add command accepts `--replace <position>` to replace one existing hook at
  its one-based event position.
- `luna pack add source git <name> <repository-url> --ref <ref>`: Adds a
  pack-local external Git alias. `--ref`, `--path`, and `--description` accept
  `-r`, `-p`, and `-d`; `--manifest` is also optional.
- `luna pack add source github <name> <owner/repository> --ref <ref>`: Adds the
  same declaration through GitHub shorthand.
- `luna pack sources`: Lists sanitized source identities, canonical refs, base
  paths, and managed-selector reference counts.
- `luna pack add reference <id> <version>`: Adds an exact composite reference.
  Repeat `--parameter <name>=<value>` (`-p`) and `--disable-hook <hook>` as
  needed. `--condition <expression>` (`-c`) makes the reference conditional;
  `--replace` updates an existing ID.
- `luna pack add tag <value>`: Adds one unique tag.
- `luna pack set <property> <value>`: Sets `id`, `name`, `version`,
  `description`, `author`, `homepage`, or `license`.
- `luna pack set parameter <name> <type>`: Creates or replaces a parameter.
  `<type>` accepts `string`, `bool`, or `enum`. Use either `--required` or
  `--required-when <expression>`, repeatable enum `--value` (`-v`),
  `--display-name`, and `--description` (`-d`); `--default` supplies a typed
  prompt or optional binding default. For a multi-select enum, add `--multiple`
  and repeat `--default` to preserve an ordered default selection. Parameters
  prompt in manifest order; `--required-when` may reference only earlier
  parameters.
- `luna pack set reference <id> <version>`: Creates or replaces a composite
  reference.
- `luna pack rm <selector>` (`luna pack remove`): Removes one exact managed
  selector. The alias applies to every `rm` subcommand below.
- `luna pack rm hook <event> <position>`: Removes one hook at its one-based
  event position.
- `luna pack rm source <name>`: Removes an unreferenced source alias.
- `luna pack rm reference|parameter|metadata <name>` and `luna pack rm tag
<value>`: Remove named declarations. ID and version cannot be removed.
- `luna pack list`, `luna pack hooks`, and `luna pack show`: Display local
  manifest contents. Hook output preserves event and declaration order.
- `luna pack validate [--allow-hidden-characters]`: Validates local and
  external selector reachability, screens managed source text, warns about
  unused source aliases, and never executes hooks or changes trust.

Every mutation validates the complete candidate and atomically replaces
`pack.yml`. Failure preserves the previous file. File, directory, target, and
hook-file input accepts either separator, rejects rooted or escaping paths,
and persists with `/`. Every pack manifest requires a non-empty `author` and
`license`; packs missing either value are excluded from discovery and search.
Pack and composite-reference IDs use alphanumeric segments separated by single
hyphens. Successful pack commands print contextual next actions, such as
adding content, viewing the manifest, or validating it.

## Pack Publishing

- `luna publish <folder> --target <source> [--allow-hidden-characters]`:
  Publishes a validated pack folder to a configured OCI source. `<folder>` is a
  project-relative directory with its root `pack.yml`; `--target` is required
  and must name a non-ignored OCI source.

Luna reads the pack ID and version only from the root `pack.yml`, validates the
complete authoring tree, and publishes one ZIP/config/manifest artifact. It
does not run pack hooks or change project configuration or lock state. It
uses the project's effective resource limits for manifest reads, authoring-tree
enumeration, archive creation, and extracted validation. It rejects an
existing version tag rather than overwriting it; successful output includes
the registry reference and verified manifest digest. There are no `--id`,
`--version`, or `--type` overrides. For GitHub Actions templates, see
[Publish private packs from GitHub
Actions](../advanced/publish-private-packs.md).

## Pack Lifecycle

- `luna install <pack-reference> [<pack-reference>...]`: Resolves and installs
  one or more pack releases.
- `luna uninstall <pack-reference> [<pack-reference>...]`: Removes one or more
  installed roots and unchanged files no longer owned by another pack. When
  supplied, each version must match the currently installed release.
- `luna outdated [--offline] [--format text|json]`: Lists installed roots with a
  newer release or changed external content. `--offline` avoids remote checks
  and reports uncertainty.
- `luna update [<pack-reference>...]`: Updates all roots or one or more selected
  roots.
- `luna mv <source> <target>` (`luna move`): Moves one managed file or all
  managed files below a directory and updates lock ownership. If files were
  moved manually, it can rebind ownership when only the targets exist.
  `--save-remap` also records the move as a reusable project mapping.
- After v1.13.0, `install`, `update`, and `uninstall` accept `--format json`
  with `--dry-run` for one pack, and `update` also for all packs. In v1.13.0,
  only `install` and `update` support `--dry-run`, and lifecycle commands do
  not support `--format`. See
  [Read a plan as JSON](commands/lifecycle.md#read-a-plan-as-json).
- `luna audit [--strict] [--fail-fast] [--format text|json]`: Reports resolved packs, dependencies,
  external alias mappings, fingerprints, refs, commits, source and target
  paths, ownership, digests, and drift or local-modification status. It also
  reports hidden Unicode in existing managed targets without changing files or
  state. `--strict` instead reports the locked integrity status for every pack- and link-managed
  target. It returns `0` when every target matches and there are no unwaived
  blocking policy findings, `2` for missing or modified targets or an unwaived
  blocking policy finding, and `1` for invalid usage or unreadable project or
  target state, including unsafe or filesystem-aliased lock paths. `--fail-fast`
  requires `--strict` and stops after the first integrity violation. Without
  `--strict`, findings remain report-only. In v1.13.0, `--strict` requires text
  output; later versions support strict JSON without changing the exit codes.
- `luna hooks history [--limit <count>]`: Shows recent local lifecycle script
  attempts newest first. It is read-only, displays 20 entries by default, and
  accepts limits from 1 through 100.

## Export patch

`luna export-patch [<pack-id>]` writes local edits to installed packs as a
UTF-8 unified patch on standard output. Give a pack ID to select one installed
pack, including a dependency. Omit it to inspect all installed packs. See
[Share a local edit with its pack author](../advanced/audit-and-recover.md#share-a-local-edit-with-its-pack-author)
for an example.

Each file diff uses the source path relative to its pack directory. Its
`LunaPack` header identifies the owning pack and locked version,
`LunaPack-Baseline-SHA256` identifies the original file bytes, and
`LunaPack-Commit` or `LunaPack-Manifest-Digest` identifies a pinned Git or OCI
release when applicable. The command reads the effective locked workspace
target, even if it was moved or remapped. It verifies the original bytes
against the lock before writing a diff.

Only unambiguous, verbatim copies of UTF-8 files from within the pack are
eligible. Both the original and the edited file must be at most 1 MiB or the
configured rendered-file limit if lower. Binary files, templates, external
files, merge and shared targets, deletions, unsafe paths, special files such as
named pipes, and diffs exceeding the line comparison limit are skipped. The
exact locked source and release must be available; newer releases cannot serve
as baselines.

For a local release, the lock must record the original `pack.yml` digest and
the selected copy source path. An older local lock without that evidence still
works for other commands, but export skips its edits. Share those edits
manually, or back them up, reinstall the original release, and reapply them.
Even edits to comments or formatting in the local `pack.yml` invalidate its
original digest. Pass `export-patch` and its arguments directly on the command
line rather than through an `@response-file`.

Skips are explained on standard error. Exit `0` means the export ran; the
patch can be empty or partial. An unknown pack ID or unreadable workspace state
returns `1`. The export runs no lifecycle or Git hooks and does not change
project files, the lock, or the legacy project Git cache. Resolving a pinned
release can contact the configured source and use the user cache.

## Machine-readable command output

The lifecycle plan and strict audit JSON contracts described below are newer
than published v1.13.0. Do not pass `--format` to lifecycle commands in that
release: Luna can treat it as a pack reference and change state before
reporting an error. See the
[v1.13.0 automation matrix](../automation.md#command-matrix-for-v1130) before
using this reference with a pinned release.

The root `luna audit`, `luna discover`, `luna outdated`, `luna search <term>`,
and `luna validate <pack-reference>` commands default to their existing text
format. Pass `--format json` for one
machine-readable JSON object. `luna install`, `luna update`, and
`luna uninstall` accept it together with `--dry-run`. The separate local-manifest `luna pack validate`
command does not accept this option.

For example:

```powershell
luna validate dotnet-gitignore --format json
```

```json
{ "schemaVersion": 1, "command": "validate", "result": { "valid": true } }
```

Standard output contains only the JSON object. Human-readable diagnostics,
logs, parser help, validation issues, and ANSI-independent progress output go
to standard error. A supported command that cannot produce its result writes
`result: null`; an invalid audit or outdated prerequisite does not add partial
result arrays. If `outdated` cannot completely inspect configured remote
sources or receives partial OCI release discovery, it fails with
`result: null` instead of reporting an incomplete catalog as fully checked.
An unsupported format is an error, writes no command data to standard output,
and keeps the process unsuccessful.

Long diagnostic messages are not wrapped by the redirected diagnostic console.
Control characters within messages, including line breaks, are shown as escapes.

Every JSON object contains an integer `schemaVersion` of `1`, a `command` value
that names the command, and `result`. For example, these are result shapes:

| Command    | Result fields                                                                                                  |
| ---------- | -------------------------------------------------------------------------------------------------------------- |
| `audit`    | `packs`, `links`, `externalSources`, and `externalFiles` arrays                                                |
| `outdated` | `updates`, `outdatedLinks`, `integrityViolations`, and `uncheckedOciPacks` arrays; Boolean `remoteRefsChecked` |
| `validate` | Boolean `valid`                                                                                                |

`luna audit --strict` has its own result with `mode`, `outcome`, `policy`,
`integrity`, and `counts` instead of the audit arrays. See
[Read strict findings as JSON](../advanced/audit-and-recover.md#read-strict-findings-as-json).

A dry run of `install`, `update`, or `uninstall` returns a plan with `mode`,
`outcome`, `complete`, `packs`, `remappings`, `files`, `sources`, `policy`, and
`hooks`. See [Read a plan as JSON](commands/lifecycle.md#read-a-plan-as-json).

Audit pack entries contain `id`, `version`, `sourcePath`, `packPath`,
`dependencies` with `id` and `version`, and `managedFiles` with `targetPath` and
`sha256`. Audit link entries contain `name`, `sourceName`, `resolvedCommit`, and
`files` with `targetPath` and `status`.

Audit external-source entries contain `packId`, `packVersion`, `alias`,
`workspaceSourceName`, `fingerprint`, `ref`, `resolvedCommit`, and `status`.
External-file entries add `sourcePath`, `targetPath`, and `sha256`. Audit JSON
also contains top-level `findings` and `summary`; see
[Audit ownership and recover drift](../advanced/audit-and-recover.md) for stable
codes and severity semantics.

Outdated update entries contain `id`, `currentVersion`, `latestVersion`, and
`reason`. Outdated-link entries contain `name` and `reasons`. Integrity
violations contain `id`, `version`, `sourceName`, `lockedManifestDigest`, and
`observedManifestDigest`; unchecked OCI entries contain `id`, `version`, and
`sourceName`. Array properties remain present when empty. Optional values use
JSON `null`.

Online outdated results set `remoteRefsChecked` to true only after every
configured update source and locked OCI release check completes. `--offline`
sets it to false.

Within schema version 1, added fields, finding codes, and values of enumerated
fields are compatible. Treat an unknown value as unsupported. Renaming or
removing a field or code, or changing its type or meaning, requires a new schema
version. Do not parse human-readable `message` wording as a stable identifier,
and do not infer process success from a finding's severity: exit behavior
remains command-specific.
The separate `luna sbom --target <target> [--output <path>]` command exports a
lock-derived dependency inventory as CycloneDX 1.6 or 1.7 JSON, or SPDX 2.3 or
3.0.1 JSON. It writes its document directly rather than using the diagnostic
envelope above.

### Export Dependency Inventory

`luna sbom` requires one of these targets:

| Target          | Document format    |
| --------------- | ------------------ |
| `cyclonedx-1.6` | CycloneDX 1.6 JSON |
| `cyclonedx-1.7` | CycloneDX 1.7 JSON |
| `spdx-2.3`      | SPDX 2.3 JSON      |
| `spdx-3.0.1`    | SPDX 3.0.1 JSON-LD |

```powershell
luna sbom --target cyclonedx-1.7 > inventory.json
luna sbom --target spdx-3.0.1 --output artifacts/inventory.spdx.json
```

The export reads validated `lunapack-lock.yml` state only. It contains resolved
packs and direct dependency edges, Luna Links, managed-file target paths, the
recorded SHA-256 digest for each managed file, and recorded source identities,
Git refs and commits, and OCI registry, repository, tag, and digest evidence.
Unavailable optional evidence is omitted. The command does not contact
catalogs, Git hosts, or OCI registries, and it does not read or rehash current
managed-file content.

Without `--output`, standard output contains only the generated JSON. With
`--output`, Luna writes UTF-8 JSON atomically at a project-relative path and
does not create missing parent directories. Both slash styles are accepted.
Rooted or escaping paths, links and reparse points in the output path,
`lunapack.yml`, `lunapack-lock.yml`, and locked managed-file targets are
rejected. A failed export preserves project configuration, lock state, managed
files, and any existing protected destination.

Inventory identifiers and collections are stable for unchanged lock state.
CycloneDX documents omit generation time. SPDX documents include one current
UTC creation timestamp and use it in document-generation identifiers, so their
bytes and document namespaces can differ while inventory identities,
relationships, and ordering remain stable.

Exported source URLs omit credentials, query strings, and fragments. Repository
coordinates, immutable resolution evidence, local source paths, and managed
target paths can still be sensitive; review the document before sharing it.
The generated document is an inventory of lock-file evidence. It is not a
signature, attestation, vulnerability report, license determination, or proof
that current managed-file bytes match the lock.

`<pack-reference>` is a pack ID or `<id>@<version>`. When version is omitted,
commands select the latest available release. `install` accepts `--dry-run`
(`-D`), `--destination` (`-d`),
`--adopt-existing` (`-a`), repeatable `--parameter` (`-p`),
`--prompt-parameters`, `--skip-parameters`, `--no-variables` (`-nv`), and
repeatable `--skip-variable` (`-sv`).
Dry runs group release selection, external sources, managed-file changes, and
lifecycle work into labeled sections with ASCII action prefixes. Lifecycle
script rows identify whether policy, `--scripts`, persisted trust, or interactive
confirmation determines consent. Already locked source identities are not
repeated as lifecycle actions. Successful installs and updates list each created, copied, replaced, merged,
skipped, preserved, or deleted managed file by default.
When the selected pack ID and version are available from multiple configured
sources, install and update output identifies the selected source name and type.
Pass `--no-file-change-output` to either command to suppress that success output;
it does not hide the plan during `--dry-run`.
Install and update accept `--allow-hidden-characters` after review of
high-confidence findings.
Install also accepts repeatable `--remap-directory <source>=<target>` and
`--remap-file <source>=<target>` options. Add `--save-remap` to persist those
mappings after a successful installation. Pack installation stores them on the
installed pack's `lunapack.yml` entry; link installation stores them in the
top-level project remapping. `--save-remap` requires at least one remapping
option. Use `@ignore` as a target to omit a matching file or directory tree from
installation and lock ownership. Updates preserve newly ignored local files
without updating them; removing the mapping allows omitted files to be installed
by a later update.

Install and update output, including dry runs, reports each effective remapping
as `remap: <pack> <declared> -> <effective> source: <source>`. The source is
`command line`, `pack '<pack>' in lunapack.yml`, `top-level remap in
lunapack.yml`, or `lunapack-lock.yml`. Ignored targets report `@ignore` as the
effective target.

`update` accepts `--dry-run` (`-D`), repeatable `--parameter`,
`--prompt-parameters`, `--skip-parameters`, `--no-variables` (`-nv`), repeatable
`--skip-variable` (`-sv`), repeatable `--remap-directory` and `--remap-file`,
`--save-remap`, and `--remove-modified`; update-all also accepts `--prompt`
(`-p`). Unlike install, update reserves `-p` for update selection, so parameter values require the long
`--parameter` form. Install and
update dry runs prompt for every configurable parameter on an active graph path
before planning. Add `--skip-parameters` to a dry run for noninteractive
planning. It cannot be combined with `--prompt-parameters` or used without
`--dry-run`. Skipping prompts still resolves declared defaults, variables,
composite bindings, and explicit `--parameter` values; an unresolved required or
active `requiredWhen` parameter fails preflight. For real operations,
`--prompt-parameters` extends
prompting from unresolved required parameters to all configurable parameters
and offers declared defaults.

Luna screens payloads selected as pack-managed files. It streams strict UTF-8
and supports UTF-8, UTF-16, and UTF-32 leading BOMs. NUL-containing or invalid
UTF-8 bytes do not fail by themselves, but later recoverable hidden controls
are still detected. Diagnostics identify the relative path, 1-based line,
1-based Unicode-scalar column, code point, and severity. During invalid UTF-8
recovery, each invalid byte occupies one scan position. Unicode `Bidi_Control`
characters and U+200B ZERO WIDTH SPACE are high-confidence findings; other
Unicode format characters and orphan variation selectors are warnings. Valid
emoji zero-width joiners and variation-selector sequences do not generate
findings.

These characters can make text display in a different order, hide separators or
filenames, split identifiers, or make a terminal warning appear trustworthy
when the underlying bytes differ. A clean-looking diff therefore does not prove
that pack content is safe to apply. Review the reported `U+` code point and the
original bytes, then use an override only for a known and reviewed case.

Managed paths reject terminal controls, hidden Unicode format characters, line
separators, and paragraph separators. Diagnostic output visibly escapes unsafe
legacy path characters. Luna retains at most 1,000 findings per payload and
reports how many more were omitted without losing blocking evidence.

For install and update, screening runs on final planned content after template
rendering and merge planning, before hooks or mutation. For `luna pack validate`
and `luna publish`, it runs on selected source content before success or
upload. High-confidence findings make those four operations fail without
changing project files, configuration, lock state, or registry content.
`--allow-hidden-characters` continues after review; it never hides diagnostics.
Warning findings remain non-blocking. `luna audit` reports all severities
without changing its exit status or mutating state.

Update parameter and variable options use install precedence and validation.
Update remapping options require exactly one pack reference. Command remappings
relocate matching managed targets during that update. `--save-remap` persists
provided mappings on that installed root and requires at least one remapping.
Update keeps the installed destination and ownership, so `--destination` and
`--adopt-existing` remain install-only.
When an updated graph no longer declares a managed target, unchanged targets
are deleted and modified targets are preserved by default, warned about, and
removed from lock ownership. `--remove-modified` explicitly deletes those
modified obsolete targets. It never overrides a strategy for a target still
declared by the new graph, and named link updates reject the option. Dry runs
label both preservation and forced deletion. Luna aborts the transaction if a
target changes after planning.
Both install and update require approval for proposed source additions and accept
`--accept-sources` for conflict-free ones. A dry run lists them as
`approval required` and never asks. `install`, `update`, and `uninstall` accept
`--scripts <prompt|run|skip>`; `prompt` is the default and requires effective
trust or interactive consent for each script hook. Interactive consent defaults
to no. Authorized scripts report inherited environment variable names outside
the configured allow-list and run with a per-hook timeout. Use
`--skip-instructions` to suppress instruction loading and display
without changing script consent behavior. Uninstall also accepts repeatable
`--parameter` (`-p`), `--no-variables` (`-nv`), and repeatable
`--skip-variable` (`-sv`) inputs.
`uninstall` accepts `--dry-run` (`-D`). The preview lists the packs that would
be removed or stay as a dependency, what happens to each of their managed files,
and how uninstall hooks are handled. When it names several packs, each one is
planned against the current state. `--dry-run` and `--remove-modified` apply
only to packs.

`install`, `update`, and `uninstall` check the command line before they process
the first reference. They exit with code `1` and change nothing when:

- an option is unknown;
- the value of `--destination`, `--parameter`, `--skip-variable`, `--scripts`,
  `--remap-file`, or `--remap-directory`
  starts with `-` or a typographic dash, as in `--destination --dry-run`,
  `-d=-D`, or `-d -1`. For a directory with such a name, put `./` before it:
  `--destination ./--dry-run`;
- another option of the command, its short alias, or a bundle such as `-Da` is
  in place of any other option value;
- a reference is not `<id>` or `<id>@<version>`. IDs consist of alphanumeric
  segments separated by single hyphens, and the version must be a semantic
  version;
- the command names a reference, and a `--parameter` value is not
  `<name>=<value>` or a `--skip-variable` value is not a variable name;
- a reference names a configured link that cannot use a supplied option:
  `--dry-run` for `install` and `uninstall`, `--dry-run` or `--remove-modified`
  for `update`.

The part of a `--parameter` value after `=` may start with a dash, as in
`--parameter level=-1`. To remap a source that starts with a dash, prefix it
with `./`, for example `--remap-file ./--name=value`.

For links, `install` and `update` ignore well-formed `--parameter` and
`--skip-variable` values and `--no-variables`, and `install` ignores
`--destination`. Rules about combining these options, or about a destination
outside the workspace, apply only when the command also names a pack. They are
then checked before the first reference is processed.

These checks do not cover whether a pack or version exists or can be applied.

Lifecycle history is stored per user in
`~/.lunapack/lifecycle-hook-history.jsonl` with at most 100 entries. It records
script start failures, cancellations, exits, authorization provenance, and
sanitized arguments, but not instructions, skipped hooks, project paths,
environment values, or output. `luna hooks history` never creates or changes
the file. Delete it manually to clear history. Missing history is empty;
unreadable or corrupt history returns a failure. See
[Use lifecycle hooks](../lifecycle-hooks.md#inspect-local-script-history) for
recorded fields and best-effort redaction limitations.

Repeat `--parameter <name>=<value>` for each selected value of a multi-select
enum. Repeated scalar names and duplicate or unknown selections are rejected.
Interactive sessions show one prepared instruction step at a time and wait for
Enter. Noninteractive sessions print all instruction content without reading
input. Dry runs report validated instruction metadata and step counts without
entering guided display.
Instruction display omits the document H1 and emphasizes headings, code, links,
bold text, and italic text when ANSI styling is available.
When more than one reference is supplied, lifecycle commands process them in
the order given. Install reuses already locked transient packs at the same
version and reports a conflict when a new root requires a different version.
An installed requested root in a multi-reference install emits a warning and is
skipped. Earlier successful references remain applied if a later valid reference
fails, for example because the pack is unknown or not installed. When an explicit
install version is unavailable but the pack exists, LunaPack suggests its latest
available version.
When a required install parameter has no command-line, composite-pack, or
project-variable value, LunaPack prompts for it. Prompts use the manifest's
display name and description when available.

`discover --versions <count>` and `search --versions <count>` (or `-v`) list
up to that many distinct eligible releases for each pack. Both commands show
the latest release by default, use separate Pack and Version columns, and order
requested releases by descending Semantic Version. The count must be from one
through 10. Both raw and composite packs appear unless `--only-composites` or
the corresponding preference enables composite-only filtering. Pass `--show-all`
to override either for one invocation. When that filter
hides raw packs, text output ends with a hint that counts the hidden packs and
names the flag or preference that hid them; JSON output omits the hint.
Releases with `directInstallable: false` never appear, even with
`--allow-draft`; draft packs remain hidden unless `--allow-draft` is passed. Dependency-only releases remain
available to composite resolution, validation, and inspection. See the
[pack manifest reference](../packs/reference/manifest.md) for
`directInstallable`.

Except for raw SBOM documents, LunaPack writes output through Spectre.Console.
Standard human output is plain, while verbose, debug, warning, and error output
has colored level prefixes. The default level is `info`; longer catalog and
lifecycle operations show a spinner. Discover,
search, audit, outdated, and variable-list results render as tables.
Successful actions are green; guidance and instruction headings use cyan.
Catalog summaries include elapsed duration. Managed-file phases and successful
scripts report their own execution duration; time spent waiting for user input
is excluded. Install and update success lines include the selected pack version.

Successful initialization, source changes, catalog exploration, installation,
updates, and uninstallation append a bounded recommendation block when a useful
next action exists. Dry runs do not claim that workspace state advanced. Missing
workspace or source prerequisites and unresolved pack references include
recovery commands while retaining a nonzero exit code. `next-steps.enabled`
controls guidance by default; use `--suppress-next-steps` with any command to
omit recommendation and recovery guidance for one invocation.

Successful commands return exit code `0`. Invalid input, validation failures,
resolution conflicts, denied trust, Git failures, and filesystem or state-write
failures return a nonzero exit code. SBOM export errors are written to standard
error so successful standard-output documents remain raw JSON. The audit,
discover, outdated, search, and validate commands use the versioned
`--format json` contract described above. In JSON mode, discover and search
return `0` with empty arrays when nothing matches.

Log-level completion uses the lower-case `verbose`, `debug`, `info`, `warning`,
and `error` values.

Catalog commands ignore invalid packs in an otherwise reachable source. Run
`validate` for a pack to see its manifest and selected-source-file issues; use
the `debug` log level to inspect ignored catalog candidates.

For common failures and recovery steps, see [Troubleshooting](../troubleshooting.md).
