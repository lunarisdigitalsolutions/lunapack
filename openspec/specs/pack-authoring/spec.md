# pack-authoring Specification

## Purpose

Define CLI behavior for creating, inspecting, validating, and incrementally
maintaining local LunaPack pack manifests without requiring direct YAML edits.

## Requirements

### Requirement: Initialize a valid pack manifest

`luna pack init` SHALL create `pack.yml` in the selected workspace only after
collecting every required manifest value. It SHALL accept `--id` and `--version`,
default the version to `1.0.0`, prompt for missing required values only when an
interactive terminal is available, and refuse to overwrite an existing
manifest. The generated manifest SHALL pass the published pack schema, use canonical YAML property names, and contain only schema-required properties plus explicitly supplied non-default optional properties. It SHALL omit optional null, empty, and default-valued metadata, managed-file, composite-pack, parameter, source, tag, and lifecycle-hook properties. Required properties SHALL remain present even when their value came from an interactive or command default. Pack IDs SHALL use alphanumeric segments joined by single hyphens. The interactive license prompt SHALL default to `MIT`.

#### Scenario: Initialize from options

- **WHEN** an author runs `luna pack init --id dotnet-api --version 1.0.0`
- **THEN** LunaPack creates a valid `pack.yml` without prompting and omits every optional empty or default-valued property

#### Scenario: Initialize interactively

- **WHEN** an author runs `luna pack init` in an interactive terminal
- **THEN** LunaPack prompts for the missing pack ID and required attribution, offers `1.0.0` as the version default and `MIT` as the license default, and writes only required properties after the resulting manifest validates

#### Scenario: Retain required defaulted values

- **WHEN** initialization uses the default version or license value for a schema-required property
- **THEN** the generated manifest includes that required property while omitting optional defaults

#### Scenario: Reject an invalid pack ID

- **WHEN** an author supplies a pack ID with any non-alphanumeric, non-hyphen
  character, repeated hyphens, or leading or trailing hyphen
- **THEN** LunaPack rejects the manifest and preserves any existing file

#### Scenario: Reject missing non-interactive input

- **WHEN** required initialization input is missing and no interactive terminal
  is available
- **THEN** LunaPack reports each missing option and does not create `pack.yml`

#### Scenario: Preserve an existing manifest

- **WHEN** `pack.yml` already exists in the selected workspace
- **THEN** initialization fails without changing the file

### Requirement: Author managed content

The CLI SHALL let authors add file, directory, and glob selectors, list their canonical manifest entries, and remove an entry by its exact selector value. Add commands SHALL support every property valid for that managed-file selector, including target, strategy, template, condition, pack-local source alias, repeatable exclusion patterns, and flattening. External path input SHALL be normalized as a safe path relative to the selected pack or external source root before persistence. A named source alias SHALL already exist in the same pack manifest. Duplicate or ambiguous selectors, invalid glob syntax, unknown aliases, escaping paths, and flattened selections with duplicate target names SHALL be rejected without changing the manifest.

#### Scenario: Add a file

- **WHEN** an author runs `luna pack add file README.md`
- **THEN** the manifest gains a file selector with source and target `README.md` that resolves from the pack source

#### Scenario: Add an external file

- **WHEN** an author runs `luna pack add file instructions/dotnet.instructions.md --source upstream --target .github/instructions/dotnet.instructions.md` for a declared alias
- **THEN** the manifest gains a source-aware file selector with the requested target

#### Scenario: Add a directory

- **WHEN** an author runs `luna pack add directory templates --source upstream --target templates`
- **THEN** the manifest gains a recursive directory selector that preserves descendant paths below `templates`

#### Scenario: Add a glob

- **WHEN** an author runs `luna pack add glob "docs/**/*.md" --source upstream --exclude "**/README.md" --target docs/standards`
- **THEN** the manifest gains a glob selector using that canonical pattern, exclusion, source alias, and target

#### Scenario: Configure managed-file behavior

- **WHEN** an author adds a selector with target, strategy, template, condition, exclusions, or flattening options
- **THEN** LunaPack persists those values using the published manifest shape

#### Scenario: Reject an unknown source alias

- **WHEN** an author adds managed content using a source alias absent from the pack manifest
- **THEN** LunaPack reports the unknown alias, recommends commands to add it, and leaves `pack.yml` unchanged

#### Scenario: Remove an exact selector

- **WHEN** an author runs `luna pack rm "docs/**/*.md"` and exactly one selector
  has that value
- **THEN** LunaPack removes that managed-file entry

#### Scenario: Reject an unsafe path

- **WHEN** an add or remove command receives a rooted or escaping source or target path
- **THEN** LunaPack reports the invalid input and leaves `pack.yml` unchanged

### Requirement: Author pack-defined Git sources

`luna pack add source git <name> <repository-url> --ref <ref>` and `luna pack add source github <name> <owner/repository> --ref <ref>` SHALL add one pack-local Git source alias to the selected manifest. Both commands SHALL accept optional `--path`, `--description`, `--manifest`, and `--workspace` options, require an explicit source identifier and ref, canonicalize the ref before writing, and reject duplicate aliases, credentials, invalid repository identities, unsafe paths, and unsupported source types. GitHub shorthand SHALL follow the workspace command's `github.com` conversion and validation rules. Every mutation SHALL validate and replace the complete manifest atomically.

#### Scenario: Add a GitHub source to a pack

- **WHEN** an author runs `luna pack add source github awesome-copilot github/awesome-copilot --ref main`
- **THEN** `pack.yml` contains alias `awesome-copilot` with `type: git`, the expanded GitHub URL, and `refs/heads/main`

#### Scenario: Require a ref

- **WHEN** an author omits `--ref` while adding a pack-defined source
- **THEN** LunaPack returns a non-success result with a complete corrective command and leaves `pack.yml` unchanged

#### Scenario: Remove an unreferenced pack source

- **WHEN** an author runs `luna pack remove source <name>` for an alias referenced by no managed file
- **THEN** LunaPack removes that source and preserves the remaining manifest

#### Scenario: Reject removal of a referenced pack source

- **WHEN** an author removes an alias still referenced by one or more managed files
- **THEN** LunaPack reports the reference count and leaves `pack.yml` unchanged

### Requirement: Author lifecycle runtime-state conditions

Hook add and replace commands SHALL accept schema-valid conditions containing `scriptsSkipped()` and `previousScriptState()`. Hook listing SHALL preserve and display the authored condition. Authoring validation SHALL reject unsupported state names and runtime-state functions outside lifecycle-hook conditions without partially changing `pack.yml`.

#### Scenario: Add a script-skip fallback instruction

- **WHEN** an author adds an instruction hook with condition `scriptsSkipped()`
- **THEN** LunaPack writes the condition to the new hook

#### Scenario: Add a previous-state condition

- **WHEN** an author adds a hook whose condition compares `previousScriptState()` with `ignored`
- **THEN** LunaPack writes a schema-valid condition and lists it with the hook

#### Scenario: Reject an unsupported state

- **WHEN** an author supplies a hook condition that compares `previousScriptState()` with an unsupported value
- **THEN** LunaPack reports the invalid condition and leaves `pack.yml` unchanged

### Requirement: Author composite parameter expression bindings

Composite reference add and replace commands SHALL preserve complete
`${{ expression }}` parameter values without evaluating or rewriting them.
Authoring validation SHALL parse the expression against parameters declared by
the referencing pack and SHALL reject malformed, undeclared, runtime-only, or
type-incompatible expressions without partially changing `pack.yml`. Reference
listing SHALL display the authored expression.

#### Scenario: Add a pass-through binding

- **WHEN** an author adds a reference parameter value `${{ parentName }}`
- **THEN** LunaPack writes and lists the expression unchanged

#### Scenario: Add a conditional binding

- **WHEN** an author adds
  `${{ iif(isAngular, "angular", "react") }}` as a reference parameter value
- **THEN** LunaPack writes a schema-valid expression binding

#### Scenario: Reject an invalid expression atomically

- **WHEN** an author adds or replaces a reference with an invalid expression
  binding
- **THEN** LunaPack reports the expression error and leaves `pack.yml` unchanged

### Requirement: Author composite references

The CLI SHALL let authors list, add, replace, and remove composite pack references. It SHALL support exact versions, literal and expression parameter bindings, disabled lifecycle hooks, and file and directory remaps accepted by the published schema. Listing SHALL display each binding and remap with its referenced pack context, and every mutation SHALL validate and replace the complete manifest atomically.

#### Scenario: Add a composite reference

- **WHEN** an author adds a pack ID with an exact version, parameter bindings, disabled hooks, and managed-target remaps
- **THEN** LunaPack writes one schema-valid composite reference

#### Scenario: Replace a composite reference

- **WHEN** an author sets an existing pack ID to a different exact version, bindings, hooks, or remaps
- **THEN** LunaPack replaces that reference without creating a duplicate ID

#### Scenario: List composite remaps

- **WHEN** an author lists a composite reference containing file and directory remaps
- **THEN** LunaPack displays each mapping with its kind, declared target, and effective target

#### Scenario: Remove a composite reference

- **WHEN** an author removes an existing composite pack ID
- **THEN** LunaPack removes only that reference

#### Scenario: Reject an invalid composite remap

- **WHEN** an author adds or replaces a composite reference with an unsafe or malformed remap
- **THEN** LunaPack reports the invalid input and leaves `pack.yml` unchanged

### Requirement: Author ordered typed lifecycle hooks

The CLI SHALL let authors list, append, replace, and remove typed hooks for `preInstall`, `postInstall`, `preUpdate`, `postUpdate`, `preUninstall`, and `postUninstall`. `luna pack add hook script command <event> <command> [arguments...]` SHALL append a command-form script, `luna pack add hook script file <event> <file> <runner> [arguments...]` SHALL append a file-form script, and `luna pack add hook instruction <event> <file>` SHALL append an instruction with optional `--templating`. Add commands SHALL accept `--replace <position>` to replace the hook at a one-based event position instead of appending. `luna pack hooks` SHALL list hooks in event and declaration order with one-based positions. `luna pack rm hook <event> <position>` SHALL remove exactly one positioned hook. The CLI SHALL preserve safe pack-relative paths and SHALL not execute or display hooks while authoring them.

#### Scenario: Append a command-form script hook

- **WHEN** an author runs `luna pack add hook script command postInstall npm install`
- **THEN** LunaPack appends a `script` hook that stores `npm` as `command` and `install` as its first argument

#### Scenario: Append a templated instruction hook

- **WHEN** an author runs `luna pack add hook instruction preInstall instructions/setup.md --templating`
- **THEN** LunaPack appends an `instruction` hook with the normalized file and enabled templating

#### Scenario: Replace a positioned hook

- **WHEN** an author adds a hook with `--replace 2` for an event containing at least two hooks
- **THEN** LunaPack replaces only the second hook and preserves the order of every other declaration

#### Scenario: Remove a positioned hook

- **WHEN** an author runs `luna pack rm hook postInstall 1`
- **THEN** LunaPack removes only the first `postInstall` hook

#### Scenario: List ordered hooks

- **WHEN** an author runs `luna pack hooks`
- **THEN** LunaPack lists each typed hook in lifecycle-event and declaration order with its one-based event position

### Requirement: Maintain pack metadata, tags, and parameters

The CLI SHALL provide `set`, `list`, and `rm` operations as applicable for every
pack metadata property, tag, and parameter declaration accepted by the
published schema. It SHALL preserve value types, enum ordering, optional
display metadata, scalar-or-multi-select shape, and multi-select default order.

#### Scenario: Set scalar metadata

- **WHEN** an author runs `luna pack set description "ASP.NET API standards"`
- **THEN** LunaPack updates only the manifest description

#### Scenario: Maintain tags

- **WHEN** an author adds or removes a valid tag
- **THEN** LunaPack persists a unique tag collection within schema limits

#### Scenario: Maintain a parameter

- **WHEN** an author sets a string, boolean, scalar enum, or multi-select enum
  parameter with supported prompt metadata and default
- **THEN** LunaPack persists a schema-valid typed declaration without changing
  selection or declaration order

#### Scenario: Reject an invalid multi-select parameter

- **WHEN** an author sets `multiple` on a non-enum parameter or supplies an
  invalid or duplicate multi-select default
- **THEN** LunaPack rejects the operation and leaves `pack.yml` unchanged

#### Scenario: Protect required metadata

- **WHEN** an author attempts to remove required metadata or set an invalid
  version
- **THEN** LunaPack rejects the operation and leaves `pack.yml` unchanged

### Requirement: Inspect and validate authoring state

`luna pack list` SHALL display managed content, references, and script hooks. `luna pack sources` SHALL display each pack-defined source's alias, sanitized repository identity, canonical ref, normalized path, and reference count. `luna pack scripts` SHALL display script details. `luna pack show` SHALL display identity, metadata, and summary counts. `luna pack validate` SHALL validate the local manifest and report actionable locations for every available violation. Validation SHALL warn without failing for an unused source declaration. When repository access is available, validation SHALL also resolve refs, base paths, selectors, exclusions, and flattened targets; inaccessible resolution SHALL return a non-success result without changing the manifest.

#### Scenario: List pack contents

- **WHEN** an author runs `luna pack list`
- **THEN** LunaPack displays canonical managed selectors, composite references, and lifecycle hook names without mutating the manifest

#### Scenario: List external sources

- **WHEN** an author runs `luna pack sources` for a pack with external sources
- **THEN** LunaPack displays each alias with sanitized identity, canonical ref, normalized path, and managed-file reference count

#### Scenario: Show a pack summary

- **WHEN** an author runs `luna pack show`
- **THEN** LunaPack displays the pack identity, version, and counts for managed files, external sources, scripts, references, parameters, and tags

#### Scenario: Validate a valid local manifest

- **WHEN** an author runs `luna pack validate` for a valid `pack.yml`
- **THEN** LunaPack reports success and exits successfully

#### Scenario: Warn about an unused external source

- **WHEN** a valid pack declares an external source that no managed file references
- **THEN** validation succeeds with a warning naming the unused alias

#### Scenario: Validate an invalid local manifest

- **WHEN** an author runs `luna pack validate` for an invalid `pack.yml`
- **THEN** LunaPack reports every available schema and resolution violation with its manifest location and exits unsuccessfully

### Requirement: Persist mutations safely

Every authoring mutation SHALL load the complete manifest, apply one requested
change in memory, validate the complete candidate against the published schema,
and replace `pack.yml` atomically only after validation succeeds. Existing
unrelated values and supported human edits SHALL remain semantically unchanged.

#### Scenario: Reject an invalid candidate

- **WHEN** a requested mutation would make the complete manifest invalid
- **THEN** LunaPack reports validation errors and preserves the original bytes

#### Scenario: Fail during replacement

- **WHEN** writing or replacing the candidate manifest fails
- **THEN** LunaPack reports failure and preserves the last complete manifest

#### Scenario: Preserve unrelated content

- **WHEN** a valid manifest contains supported values unrelated to a successful
  mutation
- **THEN** those values retain their meaning after serialization

### Requirement: Screen authored managed content during validation

`luna pack validate` SHALL screen eligible source payloads selected by the pack's managed-file declarations, including resolved external-source selections, and report findings using source-relative paths.

#### Scenario: Report a source finding during warning-only validation

- **WHEN** a managed source file contains a hidden character during warning-only rollout
- **THEN** `luna pack validate` reports the finding and succeeds if no other validation error exists

#### Scenario: Reject a high-confidence source finding

- **WHEN** enforcement is enabled and a managed source contains a high-confidence finding without an override
- **THEN** `luna pack validate` reports the finding and exits unsuccessfully

#### Scenario: Override a high-confidence validation finding

- **WHEN** enforcement is enabled and an author runs `luna pack validate --allow-hidden-characters`
- **THEN** LunaPack reports findings and continues validation without treating them as blockers

### Requirement: Author managed JSON templates from the CLI

Managed-file add commands SHALL accept `--template-format json` with
`--template` and persist both fields on the selector. A missing `--template`
flag or unsupported format SHALL cause validation to fail without rewriting
the manifest.

#### Scenario: Add a JSON template from the CLI

- **WHEN** an author runs `luna pack add file settings.json --template --template-format json`
- **THEN** the selector has `template: true` and `templateFormat: json`
