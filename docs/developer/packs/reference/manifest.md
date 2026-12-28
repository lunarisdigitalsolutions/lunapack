# Pack manifest reference

`pack.yml` declares a pack. It requires a hyphen-separated alphanumeric `id`,
non-empty `author` and `license` values, and a semantic `version`. Empty content
collections remain valid during incremental authoring. `name`, `description`,
`homepage`, `tags`, `draft`, `directInstallable`, and `replaces` are optional
metadata.
Discovery and search exclude manifests missing author or license attribution.
They also exclude draft packs unless the consumer passes `--allow-draft`.

```yml
id: example-documentation-standard
name: Documentation standard
version: 1.0.0
license: MIT
author: Lunaris Digital Solutions <info@lunaris.digital>
description: Adds the engineering documentation standard.
tags:
  - documentation
  - engineering
managedFiles:
  - source: targets/docs/standard.md
    target: docs/standard.md
```

## Release layout

Organize a catalog by pack ID and immutable release version. Keep complete
managed files under `targets/`, mirroring their default project paths, and keep
merge inputs under `fragments/<target>/`:

```text
packs/
  example-documentation-standard/
    1.0.0/
      pack.yml
      targets/
        docs/
          standard.md
      fragments/
        package.json/
          example-documentation-standard.json
      instructions/
        setup.md
```

One target is an exception: keep the merge input for `.gitattributes` under
`fragments/gitattributes/`, without the leading dot. Git hosts reject a push
that contains a directory named `.gitattributes`.

Omit directories the release does not use. Use `scripts/` for packed lifecycle
programs, `fixtures/` for isolated lifecycle test workspaces, and `examples/`
for content that is not installed. Folder names explain purpose; only manifest
selectors install content.

| Field                  | Rules                                                                                                                                                                                   |
| ---------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `id`                   | Required stable identifier: alphanumeric segments joined by single hyphens.                                                                                                             |
| `version`              | Required Semantic Version.                                                                                                                                                              |
| `name`                 | Optional non-empty human-readable name.                                                                                                                                                 |
| `author`               | Required non-empty author or maintainer attribution.                                                                                                                                    |
| `draft`                | Optional visibility marker. Defaults to `false`; drafts require `--allow-draft` in discovery and search but remain available to direct commands.                                        |
| `directInstallable`    | Optional Boolean. Defaults to `true`; `false` reserves a release for composite dependencies and excludes it from discover/search and install, update, and outdated root selection.      |
| `homepage`             | Optional absolute HTTP or HTTPS URI.                                                                                                                                                    |
| `license`              | Required non-empty license identifier or expression.                                                                                                                                    |
| `managedFiles`         | Each entry has one `source`, `directory`, or `glob` selector and a non-empty project-relative `target` that cannot contain `.` or `..` segments.                                        |
| `packs`                | Each composite reference has a hyphen-separated alphanumeric ID and an exact version. Optional `condition` selects whether the reference participates in lifecycle planning.            |
| `parameters`           | Ordered identifier-named `string`, `bool`, or `enum` declarations. Enums require unique values and may set `multiple: true`; multi-select defaults are unique arrays of allowed values. |
| Reference `parameters` | Literal string, Boolean, unique string-array, or exact `${{ expression }}` bindings for a referenced pack. Runtime validation checks the result against the target declaration.         |
| `condition`            | Boolean, comparison, membership, and `isDefault(identifier)` expressions joined with logical operators.                                                                                 |
| `replaces`             | Optional list of up to 16 unique earlier IDs of this pack. Redirects the same version of each ID to this release.                                                                       |
| `strategy`             | `copy` with `overwrite`, `fail-if-exists`, `skip-if-exists`, or `backup-and-overwrite`; or `merge` with `lines`, `section`, or `json`.                                                  |
| `tags`                 | Optional list of up to 15 unique, non-empty tags. Search matches tags; discover lists them, and inspect previews the first five.                                                        |
| `template`             | Enables Scriban parsing. Defaults to `false`; set `true` only when this source uses parameters or Scriban functions.                                                                    |
| `templateFormat`       | Optional managed-file format. Use `json` with `template: true` to enable `json.string` and check each rendered source as JSON during planning.                                          |
| `hooks`                | Ordered `script` or `instruction` declarations grouped by lifecycle event.                                                                                                              |

## Direct installability

Set `directInstallable: false` when a release should be used only as a composite
dependency. It remains in the catalog and can still be resolved by composite
packs; `luna inspect` and `luna validate` can still find it. Filtering happens
before release selection, so a newer dependency-only release does not hide an
older directly installable release.

This metadata is a compatibility signal, not a security boundary: older Luna
versions may ignore it and install the pack directly.

### Decide whether a pack is directly installable

Keep the default, directly installable, unless every statement in the second
column is true.

| Keep it directly installable when one is true                                 | Set `directInstallable: false` when all are true                        |
| ----------------------------------------------------------------------------- | ----------------------------------------------------------------------- |
| It gives a result on its own, together with its dependencies.                 | It does nothing useful until another pack uses it.                      |
| Someone could want it without the rest of the composites that include it.     | A small, directly installable pack with the same purpose includes it.   |
| The smallest pack that includes it also installs much that is not needed.     | Nobody would search for it by name.                                     |
| It has its own usage example, parameters for consumers, or setup instruction. | It is a shared helper, a fragment, or one line that a composite covers. |

A pack can be part of a composite and still be directly installable. When in
doubt, keep it installable: a dependency-only release cannot be installed or
updated as a requested root, so hiding a pack later affects projects that
already installed it.

## Earlier pack IDs

Use `replaces` when a pack gets a new ID:

```yml
id: repository-gitignore
version: 1.0.0
replaces:
  - gitignore-baseline
```

This release redirects `gitignore-baseline@1.0.0` to `repository-gitignore@1.0.0`.
Other versions of the earlier ID are not affected, and later versions of the new
pack do not repeat the list. An entry cannot be the pack's own ID. Redirects
apply only within one configured source. A `draft` release does not redirect
consumers. See
[Rename a pack](../how-to/rename-a-pack.md).

## Parameters

Parameter declaration order is prompt order. Luna prompts each root pack's
parameters before walking its references, then follows active references in
manifest order. When a reference condition is false, parameters belonging only
to that inactive branch are not prompted. A shared dependency remains
promptable when another active reference reaches it.

Use `required: true` for an unconditional input or `requiredWhen` for a
conditional input. These properties are mutually exclusive. `requiredWhen`
uses the same Boolean, comparison, membership, `isDefault(identifier)`, `&&`,
`||`, `!`, and parenthesized expressions as `condition`. Every parameter named
by `requiredWhen` must appear earlier in the same `parameters` mapping.

```yml
parameters:
  features:
    type: enum
    multiple: true
    values: [api, web]
    default: [api]
  useDefaults:
    type: bool
    default: true
  apiName:
    type: string
    requiredWhen: isDefault(useDefaults) && "api" in features
```

`apiName` is required only when both predicates are true. Do not alphabetize
parameters when their prompt dependency requires another declaration first.

### Composite parameter expressions

A referenced pack parameter accepts a typed expression when its complete
string value uses `${{ expression }}`. A parameter identifier passes through
its resolved value. `iif(condition, whenTrue, whenFalse)` uses the condition
grammar for its first argument and returns one compatible branch:

```yml
parameters:
  frameworkName:
    type: string
    default: react
  isAngular:
    type: bool
    default: false
packs:
  - id: example-web-framework
    version: 1.0.0
    parameters:
      framework: '${{ frameworkName }}'
      template: '${{ iif(isAngular, "angular", "react") }}'
```

The expression can reference only parameters declared by the pack containing
the reference. Direct identifiers preserve string, Boolean, enum, and
multi-select values. `iif` branches can be quoted strings, Boolean literals,
parameter identifiers, or nested `iif` calls, and both branches must have
compatible types. Runtime lifecycle functions are not available.

The marker must occupy the complete trimmed value. A value such as
`prefix-${{ frameworkName }}` remains a literal string. Unknown parameters,
cycles, unresolved dependencies, and results incompatible with the referenced
parameter declaration fail before prompting or project mutation.

## Lifecycle hooks

Optional `hooks` arrays run or display ordered work around install, update, and
uninstall.
Each declaration is a `script` or `instruction`. Script hooks use either a
direct executable command or a packed file with an explicit runner. Arguments
are Scriban templates rendered from resolved pack parameters. Each rendered
item remains one literal argv value, not part of a shell command string.

```yml
hooks:
  preInstall:
    - type: instruction
      file: instructions/setup.md
      templating: true
      condition: isDefault(projectType)
    - type: script
      file: scripts/setup.ps1
      runner: pwsh
      arguments:
        - -ProjectType
        - '{{ projectType }}'
      description: Configure project tooling.
  postUpdate:
    - type: script
      command: dotnet
      arguments:
        - tool
        - restore
  postUninstall:
    - type: instruction
      file: instructions/cleanup.md
```

Supported hook names are `preInstall`, `postInstall`, `preUpdate`, `postUpdate`,
`preUninstall`, and `postUninstall`. Script items require `type: script`. Packed-file scripts require
both `file` and `runner`; direct scripts require `command`. Instruction items
require `type: instruction` and a pack-relative Markdown `file`; optional
`templating: true` enables Scriban before display. Hook order within each event
is significant. Optional `condition` uses the same parameter expressions as a
managed file and omits the hook when false. `isDefault(parameterName)` compares
the resolved value with an explicitly declared default. Hook conditions also
support `scriptsSkipped()` and comparisons of `previousScriptState()` with
`succeeded`, `failed`, `skipped`, `cancelled`, `ignored`, or `none`. These
runtime functions are invalid in managed-file, pack-reference, and
`requiredWhen` conditions. A composite reference
can set `disabledHooks` to suppress every typed hook in selected events for that
transient pack.

```yml
id: example-application-foundation
version: 1.0.0
license: MIT
author: Lunaris Digital Solutions <info@lunaris.digital>
packs:
  - id: example-documentation-standard
    version: 1.0.0
    disabledHooks:
      - preInstall
      - postUpdate
    remap:
      directories:
        docs: docs/internal
      files:
        docs/generated.md: '@ignore'
```

Consumers select `luna install`, `luna update`, and `luna uninstall` behavior with
`--scripts prompt|run|skip`. Prompt mode requires a matching source or
source-plus-pack trust entry, or interactive approval for each untrusted hook.
Run mode permits all non-suppressed scripts for one invocation; skip mode runs
no scripts. `--skip-instructions` independently prevents instruction loading
and display. Scripts execute with the invoking user's authority, so authors
should keep them minimal and describe externally visible effects. Instructions
never execute and do not use script trust. Argument and instruction rendering
occurs before dry-run formatting; script arguments render before trust
authorization. `command`, `runner`, and `file` remain literal. See
[Use Scriban templates](../how-to/use-scriban-templates.md).

Uninstall resolves hooks from the exact releases recorded in the lock file. If
their source is unavailable, LunaPack warns and proceeds without uninstall hooks.

Manifests using the former top-level `scripts` map must migrate to `hooks`, turn
each event value into an array, and add `type: script` to every declaration.
LunaPack rejects the old shape so mixed ordering cannot be ambiguous.

CLI authoring migration is direct:

- Replace `luna pack add script ...` with `luna pack add hook script ...`.
- Replace `luna pack rm script <event>` with `luna pack rm hook <event>
<position>`.
- Replace `luna pack scripts` with `luna pack hooks`.

The version directory containing the manifest is the pack root. Source
selectors read from that root; directory and glob matches retain their relative
paths below the target.

Managed-file `target` values are portable pack defaults. Composite references
can declare subtree defaults under `remap.directories` and `remap.files`.
Consumers can override them in project-level `lunapack.yml` configuration or
through `luna install` options. See
[Remap managed targets](../../remap-targets.md) for
mapping syntax, precedence, lifecycle retention, and explicit relocation.

LunaPack rejects rooted and escaping targets. Before mutation it also rejects
existing symbolic-link, junction, or reparse-point ancestors inside the
workspace. Replacing a hard-linked target creates a new file identity so other
names retain their prior content. A same-user process can still race path
inspection and use; do not run LunaPack concurrently with an untrusted local
process that can modify the workspace.

Selected source files copy as-is unless their selector sets `template: true`.
Template-enabled files are UTF-8 Scriban templates. Resolved parameter names are
available as template globals, and supported date-time functions are available.
Templates cannot access the filesystem, host services, or custom functions.

`templateFormat: json` applies to selected managed files only. It reserves
the parameter name `json` in the declaring pack. Each rendered file must be
one UTF-8 JSON value, without comments, trailing commas, or a byte order mark,
and with at most 64 levels of nesting. Existing template source and rendered
output byte limits still apply, including the bytes added by escaping. Format
validation runs before applying the managed-file strategy; `merge:json` has
its own requirements for the source and target.

Omit `templateFormat` to retain raw Scriban rendering. Lifecycle script
arguments and instruction hooks do not gain `json.string`. Use a Luna release
that supports `templateFormat: json` to consume packs that opt in: older
releases may ignore the format field, and do not provide the helper.

See [Add managed content](../how-to/add-managed-content.md) for selector and copy
behavior, and [Merge content into shared files](../how-to/merge-managed-content.md)
for exact line, section, and JSON merge semantics.
