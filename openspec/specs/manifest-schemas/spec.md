# manifest-schemas Specification

## Purpose

Define machine-readable contracts for LunaPack project configuration, lock state, and local pack manifests.

## Requirements

### Requirement: Publish project-manifest schema

The repository SHALL publish a JSON Schema under `projects/schema/` for `lunapack.yml`. The schema SHALL require schema version `1`, define local, Git, and OCI source entries, and define requested root pack references. A Git source SHALL require a repository URL and SHALL allow optional `ref`, optional repository-relative `path`, and optional `timeoutSeconds` from 1 through 300. Requested root pack references SHALL include an ID and MAY include an explicit Semantic Version request or managed-file target remapping. The schema SHALL reject absolute local source paths, unsafe Git source paths, unsupported source types, resolved source provenance, managed file ownership, digests, and unknown required-state omissions. Existing valid local-source configuration SHALL remain valid.

#### Scenario: Validate an initialized manifest

- **WHEN** the schema validates a manifest created by `luna init`
- **THEN** validation succeeds

#### Scenario: Validate pack-specific remapping

- **WHEN** the schema validates a requested pack with file or directory remapping
- **THEN** validation succeeds

#### Scenario: Validate a Git source

- **WHEN** the schema validates a Git source with a repository URL and optional valid ref, path, and timeout
- **THEN** validation succeeds

#### Scenario: Reject an unsupported source type

- **WHEN** the schema validates a manifest containing a source type other than local, Git, or OCI
- **THEN** validation fails

#### Scenario: Reject an unsafe Git source path

- **WHEN** the schema validates a Git source path that is absolute or escapes the repository root
- **THEN** validation fails

#### Scenario: Reject an absolute local source path

- **WHEN** the schema validates a local source path rooted at a filesystem drive, UNC location, or root directory
- **THEN** validation fails

#### Scenario: Reject resolved installation state in configuration

- **WHEN** the schema validates `lunapack.yml` containing a resolved source path, managed-file list, or content digest
- **THEN** validation fails

### Requirement: Publish project lock-file schema

The repository SHALL publish a JSON Schema under `projects/schema/` for `lunapack-lock.yml`. The schema SHALL require its explicit schema version and a resolved pack graph with exact pack identity and version, source provenance, composite references, and managed target-path SHA-256 records. Git-sourced pack provenance SHALL record the repository URL, requested ref when configured, configured repository path when configured, and the resolved commit SHA. A pack that uses an external source SHALL record each used pack-local source alias, its authoritative workspace source identifier, normalized fingerprint, canonical requested ref, and resolved commit. Each externally sourced managed-file record SHALL identify its owning pack, pack version, pack-local source alias, workspace source identifier, fingerprint, source-relative path, effective target, and installed content hash. The schema SHALL reject unknown lock schema versions and incomplete resolved pack or external-source records. Existing valid local-source and Git-source lock records that contain no external-source provenance SHALL remain valid.

#### Scenario: Validate resolved composite lock state

- **WHEN** the lock schema validates the state produced for a composite pack and its transitive packs
- **THEN** validation succeeds

#### Scenario: Validate Git-resolved lock state

- **WHEN** the lock schema validates a Git-sourced pack record with its repository URL and resolved commit SHA
- **THEN** validation succeeds

#### Scenario: Validate external-source provenance

- **WHEN** the lock schema validates an externally sourced file and its pack alias mapping with all required identity, revision, path, ownership, and hash fields
- **THEN** validation succeeds

#### Scenario: Reject incomplete resolved state

- **WHEN** the lock schema validates a resolved pack record without source provenance, an exact version, or a required managed-file digest
- **THEN** validation fails

#### Scenario: Reject Git provenance without a resolved commit

- **WHEN** the lock schema validates a Git-sourced pack or external-source record without a resolved commit SHA
- **THEN** validation fails

### Requirement: Publish local pack-manifest schema

The repository SHALL publish a JSON Schema under `projects/schema/` for `pack.yml`. The schema SHALL require a pack identity, semantic version, non-empty author, and non-empty license. It SHALL allow empty managed-file and composite-pack collections for incremental authoring. It SHALL allow optional non-empty name and homepage metadata, an optional human-readable package description, and up to 15 unique, non-empty tags. A complete distributable pack MAY declare managed-file entries, composite pack references, or both. Each composite reference SHALL contain a pack ID and an exact Semantic Version and MAY bind identifier-named string or boolean parameters for its referenced pack. Managed-file selectors MAY set `template` to opt into Scriban parsing; it defaults to false.

The schema SHALL allow an optional `draft` Boolean that defaults to false. Discovery and search SHALL omit draft packs unless `--allow-draft` is specified. Commands that resolve a directly specified pack SHALL continue to resolve draft packs.

The schema SHALL allow an optional `sources` mapping whose keys are pack-local aliases and whose values are Git source declarations. Each declaration SHALL require `type: git`, a credential-free repository URL, and an explicit ref, and MAY contain a safe repository-relative base `path` and non-empty `description`. Pack-defined local sources and credential placeholders SHALL be invalid. Managed-file selectors MAY name a declared source alias and MAY select a file, recursive directory, or glob with repeatable exclusion patterns and optional flattening. Source and exclusion paths SHALL be relative and SHALL not escape the resolved source root. A selector without a source alias SHALL continue to resolve from the pack source. Lifecycle scripts SHALL resolve only from the pack source and SHALL not reference an external source.

#### Scenario: Reject a manifest without required attribution

- **WHEN** the schema validates a manifest without author or license metadata
- **THEN** validation fails

#### Scenario: Validate optional metadata

- **WHEN** the schema validates a manifest with non-empty name, author, homepage,
  and license values
- **THEN** validation succeeds

#### Scenario: Hide a draft pack from default catalog output

- **WHEN** discovery or search encounters a manifest with `draft: true`
- **THEN** the pack is omitted unless `--allow-draft` is specified

#### Scenario: Resolve a directly specified draft pack

- **WHEN** a lifecycle or inspection command directly references a draft pack
- **THEN** the pack resolves normally

#### Scenario: Reject a pack manifest without attribution

- **WHEN** a pack manifest includes an empty author or license value
- **THEN** validation fails because attribution must be non-empty

#### Scenario: Reject invalid optional metadata

- **WHEN** optional name or homepage metadata is empty or the homepage is not a
  supported absolute URI
- **THEN** validation fails

#### Scenario: Preserve manifests without a description

- **WHEN** the schema validates an existing complete pack manifest without a description
- **THEN** validation succeeds

#### Scenario: Reject an incomplete pack identity

- **WHEN** the schema validates a pack manifest without an ID or version
- **THEN** validation fails

#### Scenario: Reject an incomplete pack manifest

- **WHEN** the schema validates a pack manifest without a complete identity or
  with an incomplete managed-file declaration
- **THEN** validation fails

#### Scenario: Validate the dotnet gitignore pack manifest

- **WHEN** the schema validates the repository's `dotnet-gitignore` pack manifest
- **THEN** validation succeeds

#### Scenario: Validate a manifest with a description

- **WHEN** the schema validates a pack manifest with a description and a managed-file declaration or composite pack reference
- **THEN** validation succeeds

#### Scenario: Validate bounded pack tags

- **WHEN** the schema validates a pack manifest with up to 15 unique, non-empty tags
- **THEN** validation succeeds

#### Scenario: Reject excessive pack tags

- **WHEN** the schema validates a pack manifest with more than 15 tags
- **THEN** validation fails

#### Scenario: Preserve file-only manifests

- **WHEN** the schema validates an existing complete pack manifest that declares managed files but no composite references or external sources
- **THEN** validation succeeds

#### Scenario: Validate a contentless composite manifest

- **WHEN** the schema validates a pack manifest with one or more composite references and no managed files
- **THEN** validation succeeds

#### Scenario: Reject an incomplete or unpinned composite reference

- **WHEN** the schema validates a pack manifest without a managed-file or composite declaration, or with a composite reference lacking an exact version
- **THEN** validation fails

#### Scenario: Validate composite reference parameter bindings

- **WHEN** a composite reference binds identifier-named string or boolean parameters
- **THEN** the pack manifest is valid

#### Scenario: Reject a source declaration in a pack manifest

- **WHEN** a pack manifest declares a source that is local, lacks an explicit ref, contains credentials, or otherwise violates the pack-defined Git source contract
- **THEN** validation fails

#### Scenario: Validate a pack-defined Git source

- **WHEN** a pack manifest declares a credential-free Git source with an explicit ref and a managed file references its alias
- **THEN** validation succeeds

#### Scenario: Reject a pack-defined local source

- **WHEN** a pack manifest declares a source with `type: local`
- **THEN** validation fails

#### Scenario: Reject an unpinned pack-defined source

- **WHEN** a pack manifest declares a Git source without a ref
- **THEN** validation fails

#### Scenario: Reject an unknown source alias

- **WHEN** a managed-file selector names an alias absent from the pack's `sources` mapping
- **THEN** validation fails

#### Scenario: Reject an external lifecycle script

- **WHEN** a lifecycle script attempts to select its file from a pack-defined external source
- **THEN** validation fails

#### Scenario: Preserve a managed file without template parsing

- **WHEN** a managed-file selector omits `template`
- **THEN** the manifest is valid and the selector defaults to non-template handling

### Requirement: Define Luna Link configuration

The version-1 `lunapack.yml` JSON Schema SHALL allow an optional `links` mapping
keyed by a LunaPack pack-ID-shaped name. Each link SHALL require a configured
source name and a non-empty unique `includes` array. It SHALL allow unique
`excludes`, an optional project-relative base `path`, optional project-relative
`target`, optional Git `ref`, optional project-relative `stripPrefix`, and
optional boolean `flatten`. The schema SHALL reject unknown properties, rooted
or syntactically escaping paths, empty selectors, and invalid names. Existing
valid version-1 configurations that omit links SHALL remain valid.

#### Scenario: Validate a complete link definition

- **WHEN** the schema validates a link with source, includes, excludes, base path, target, Git ref, strip prefix, and flattening
- **THEN** validation succeeds when every value has the required type and safe syntax

#### Scenario: Validate existing configuration without links

- **WHEN** the schema validates an existing version-1 project configuration that omits `links`
- **THEN** validation succeeds without a schema-version migration

#### Scenario: Reject an unsafe link path

- **WHEN** a link base path, target, or strip prefix is rooted or contains a parent traversal segment
- **THEN** project-configuration schema validation fails

### Requirement: Define resolved Luna Link state

The current `lunapack-lock.yml` JSON Schema SHALL allow a resolved `links`
mapping keyed by link name. Each record SHALL require configured-source identity,
a canonical SHA-256 digest of the installed definition, and a non-empty
selected-file collection. Git-backed records SHALL require the effective ref and
immutable resolved commit. Each selected-file record SHALL require normalized
source path, declared target identity, effective project-relative target path,
and installed SHA-256 content digest. Existing valid lock files that omit links
SHALL remain valid.

#### Scenario: Validate resolved Git link state

- **WHEN** the lock schema validates a Git link record with source identity, definition digest, effective ref, resolved commit, and complete selected-file records
- **THEN** validation succeeds

#### Scenario: Validate resolved local link state

- **WHEN** the lock schema validates a local link record with source identity, definition digest, and complete selected-file records but no Git commit
- **THEN** validation succeeds

#### Scenario: Reject incomplete selected-file ownership

- **WHEN** a resolved link file omits its source path, declared target, effective target, or installed digest
- **THEN** lock-file schema validation fails

#### Scenario: Reject an unsafe effective target

- **WHEN** a resolved pack or Luna Link records an effective target that is
  rooted or contains a current-directory or parent-directory segment
- **THEN** lock-file schema validation fails

### Requirement: Maintain schema compatibility deliberately

The project configuration schema SHALL retain explicit schema version `1`, and the lock-file schema SHALL use its own explicit schema version. LunaPack SHALL not support the former version-1 document shape that contains resolved source provenance or managed-file ownership. Future incompatible lock-file changes SHALL use a new lock-file schema version.

#### Scenario: Reject an unknown schema version

- **WHEN** either schema validates a document with an unsupported schema version
- **THEN** validation fails

#### Scenario: Reject a former combined-state manifest

- **WHEN** LunaPack reads a version-1 `lunapack.yml` that contains resolved source provenance, managed-file ownership, or content digests
- **THEN** it rejects the document as invalid project configuration

### Requirement: Publish scoped insecure Git preference

The `lunapack.yml` schema SHALL allow optional Boolean
`preferences.git.allowInsecureTransport`. The user-settings schema SHALL allow
the same preference under `global.preferences` and
`projects.<canonical-project-key>.preferences`. Existing version-1 project
configurations without this preference SHALL remain valid.

#### Scenario: Validate project-scoped preference

- **WHEN** a version-1 project configuration sets
  `preferences.git.allowInsecureTransport` to a Boolean
- **THEN** the project schema accepts the configuration

#### Scenario: Validate global and user-project preferences

- **WHEN** user settings set `git.allowInsecureTransport` under global or
  canonical project preferences to a Boolean
- **THEN** the user-settings schema accepts the settings

#### Scenario: Reject a non-Boolean preference

- **WHEN** either schema contains a non-Boolean
  `git.allowInsecureTransport` value
- **THEN** schema validation fails

### Requirement: Record optional local patch export evidence in the version-1 lock

A resolved local pack MAY record `localManifestSha256` as the digest of the
original `pack.yml` bytes, using 64 hexadecimal characters. A managed file MAY
record `localCopySourcePath` as the pack-relative source selected for a
pack-local verbatim copy. The fields SHALL be optional for lock compatibility.

#### Scenario: Load a lock without local export evidence

- **WHEN** an existing version-1 lock omits these fields
- **THEN** the lock remains valid without backfilling the evidence

### Requirement: Represent optional pack destinations in version-1 state

The project-configuration and lock-file schemas SHALL allow an optional,
non-empty, project-relative `destination` for directly requested packs. The
lock-file schema SHALL allow the corresponding resolved destination while
retaining every effective managed target path and digest. Existing valid
version-1 state files that omit destination metadata SHALL remain valid.

#### Scenario: Validate destination-installed pack state

- **WHEN** the schemas validate state written after a destination-installed
  pack succeeds
- **THEN** the project configuration and lock file both validate and retain the
  requested destination

#### Scenario: Validate existing state without a destination

- **WHEN** the schemas validate a pre-destination version-1 configuration and
  lock file
- **THEN** validation succeeds without a schema-version migration

#### Scenario: Reject an unsafe persisted destination

- **WHEN** either schema validates an absolute destination or one that escapes
  the project root
- **THEN** validation fails

### Requirement: Define typed pack parameters

The `pack.yml` schema SHALL allow an optional `parameters` mapping keyed by a
non-empty parameter name. Each parameter declaration SHALL require a `type` of
`string`, `bool`, or `enum`; its `required` flag SHALL default to false. An
`enum` declaration SHALL contain a non-empty, unique collection of allowed
string `values` and MAY set `multiple` to true; other parameter types SHALL
reject `values` and `multiple`. An omitted `multiple` property SHALL be
equivalent to false. A parameter MAY declare non-empty `displayName` and
`description` strings for interactive prompts. A parameter MAY define a
`default` matching its declared type. A scalar enum default SHALL be one of its
declared values. A multi-select enum default SHALL be a unique array containing
zero or more declared values. A parameter MAY declare a non-empty
`requiredWhen` expression using the shared condition grammar instead of
`required`; declaring both SHALL be invalid. Every parameter referenced by
`requiredWhen` SHALL occur earlier in the same ordered parameter mapping.
Existing valid version-1 pack manifests without parameters, `multiple`, or
`requiredWhen` SHALL remain valid.

#### Scenario: Validate an enum parameter declaration

- **WHEN** schema validation receives a parameter with type `enum`, a required
  flag, and distinct allowed string values
- **THEN** the pack manifest is valid

#### Scenario: Validate a multi-select enum declaration

- **WHEN** schema validation receives an enum parameter with `multiple: true`
  and distinct allowed string values
- **THEN** the pack manifest is valid

#### Scenario: Reject multiple on another parameter type

- **WHEN** schema validation receives a string or boolean parameter with a
  `multiple` property
- **THEN** the pack manifest is invalid

#### Scenario: Validate parameter display metadata

- **WHEN** a parameter declaration contains display name and description text
- **THEN** the pack manifest is valid

#### Scenario: Reject an unconstrained enum declaration

- **WHEN** schema validation receives an enum parameter without values or with
  duplicated values
- **THEN** the pack manifest is invalid

#### Scenario: Validate a typed parameter default

- **WHEN** a string or boolean parameter declares a default of the matching type
- **THEN** the pack manifest is valid

#### Scenario: Validate a multi-select enum default

- **WHEN** a multi-select enum default is an empty array or a unique array of
  values from its allowed set
- **THEN** the pack manifest is valid

#### Scenario: Reject an invalid enum default

- **WHEN** an enum default has the wrong scalar-or-array shape, contains a
  duplicate, or contains a value outside its declared values
- **THEN** the pack manifest is invalid

#### Scenario: Validate conditional requiredness

- **WHEN** a parameter declares `requiredWhen` using Boolean, comparison,
  membership, or `isDefault` expressions over earlier parameters
- **THEN** the pack manifest is valid

#### Scenario: Reject ambiguous requiredness

- **WHEN** a parameter declares both `required` and `requiredWhen`
- **THEN** the pack manifest is invalid

#### Scenario: Reject forward requiredness dependency

- **WHEN** `requiredWhen` references itself, a later parameter, or an undeclared
  parameter
- **THEN** the pack manifest is invalid

### Requirement: Define remapping on composite references

Each composite pack reference in `pack.yml` SHALL allow an optional `remap` mapping with optional `directories` and `files` mappings equivalent to project pack remapping. Every key and non-`@ignore` value SHALL be a non-empty safe project-relative path. Existing composite references that omit `remap` SHALL remain valid.

#### Scenario: Validate composite reference remapping

- **WHEN** a composite reference declares valid file and directory remaps
- **THEN** the pack manifest is valid and preserves both mapping collections

#### Scenario: Validate a composite ignore mapping

- **WHEN** a composite reference maps a file or directory to the exact value `@ignore`
- **THEN** the pack manifest is valid and preserves the exclusion mapping

#### Scenario: Reject an unsafe composite remap

- **WHEN** a composite reference declares an empty, rooted, or escaping remap path
- **THEN** the pack manifest is invalid

### Requirement: Define expression bindings on composite references

Each composite reference parameter binding in `pack.yml` SHALL continue to
accept literal string, Boolean, and unique string-array values. It SHALL also
accept a string whose complete value has the form `${{ expression }}`. An
expression SHALL use the shared condition grammar and SHALL additionally allow
a parameter identifier as a typed value or
`iif(condition, whenTrue, whenFalse)` as a typed conditional value. String
literals inside `iif` SHALL remain quoted. Expression markers embedded within
other text SHALL remain literal strings.

Binding expressions SHALL reject lifecycle-only functions, undeclared source
parameters, incompatible branch types, cycles, unresolved values, and results
incompatible with the referenced parameter declaration.

#### Scenario: Validate a pass-through binding

- **WHEN** a composite reference binds a parameter to `${{ parentName }}` and
  the referencing pack declares `parentName`
- **THEN** the manifest accepts the binding expression

#### Scenario: Validate a conditional binding

- **WHEN** a composite reference binds a parameter to
  `${{ iif(isAngular, "angular", "react") }}`
- **THEN** the manifest accepts the typed conditional expression

#### Scenario: Preserve literal strings

- **WHEN** a composite reference binding contains text other than one complete
  `${{ expression }}` marker
- **THEN** LunaPack treats the complete value as a literal string

#### Scenario: Reject an invalid binding expression

- **WHEN** a binding expression references an undeclared parameter, uses a
  lifecycle-only function, contains incompatible `iif` branches, or forms a
  dependency cycle
- **THEN** LunaPack rejects the pack before project mutation

### Requirement: Define conditional pack declarations

The `pack.yml` schema SHALL allow an optional string `condition` on each managed-file and lifecycle-hook declaration. LunaPack SHALL evaluate both with the shared parameter expression grammar. That grammar SHALL support `isDefault(identifier)` for parameters with an explicit default, including negation and composition with existing logical operators. Lifecycle-hook conditions SHALL additionally support `scriptsSkipped()` as a boolean expression and `previousScriptState()` as a string-valued expression comparable with `succeeded`, `failed`, `skipped`, `cancelled`, `ignored`, and `none`. Runtime-state functions SHALL be invalid in managed-file conditions, composite-reference conditions, and parameter requiredness expressions. Existing manifests that omit `condition` SHALL remain valid.

Manifest validation SHALL parse every managed-file, composite-reference, and lifecycle-hook condition with that grammar and SHALL report a condition that cannot be parsed as a validation issue that names the pack, the declaration, and the condition. Validation of one manifest SHALL accept a parameter name that the manifest does not declare, because another pack in the graph can declare it.

#### Scenario: Reject a condition that cannot be parsed

- **WHEN** a managed-file, composite-reference, or lifecycle-hook condition
  contains a single-quoted string literal or another syntax error
- **THEN** manifest validation reports an issue that names the pack, the
  declaration, and the condition

#### Scenario: Validate a managed file without a condition

- **WHEN** schema validation receives an existing managed-file declaration
  without a condition
- **THEN** the pack manifest is valid

#### Scenario: Select a lifecycle instruction for a default value

- **WHEN** an instruction hook condition uses `isDefault(identifier)` and the
  resolved value equals that parameter's declared default
- **THEN** LunaPack includes the instruction in lifecycle planning

#### Scenario: Omit a lifecycle hook for an overridden default

- **WHEN** a lifecycle hook condition uses `isDefault(identifier)` and the
  consumer overrides that parameter
- **THEN** LunaPack omits the hook before instruction loading or script
  authorization

#### Scenario: Reject a default predicate without a default

- **WHEN** a condition uses `isDefault(identifier)` for a parameter without an
  explicit default
- **THEN** LunaPack rejects the condition before project mutation

#### Scenario: Validate runtime-state lifecycle conditions

- **WHEN** lifecycle hooks use `scriptsSkipped()` or compare `previousScriptState()` with a supported state
- **THEN** the pack manifest is valid

#### Scenario: Reject runtime state outside a lifecycle hook

- **WHEN** a managed file, composite reference, or parameter requiredness expression uses a runtime-state function
- **THEN** LunaPack rejects the declaration before project mutation

#### Scenario: Reject an unknown previous script state

- **WHEN** a lifecycle condition compares `previousScriptState()` with an unsupported state
- **THEN** LunaPack rejects the condition before project mutation

### Requirement: Define project variables

The `lunapack.yml` schema SHALL allow an optional `variables` mapping whose
non-empty names map to string values, boolean values, or unique arrays of
strings. Arrays SHALL preserve their declared order and provide values for
multi-select enum parameters. Existing valid version-1 project configuration
without variables or array values SHALL remain valid.

#### Scenario: Validate configured template variables

- **WHEN** schema validation receives project configuration with string,
  boolean, and unique string-array variable values
- **THEN** the project manifest is valid

#### Scenario: Reject a non-scalar project variable

- **WHEN** schema validation receives a project variable whose value is not a
  string, boolean, or unique string array
- **THEN** the project manifest is invalid

### Requirement: Define multi-select composite parameter bindings

The `pack.yml` schema SHALL allow a composite reference parameter binding to
contain a unique array of strings for a referenced multi-select enum parameter.
The schema SHALL preserve existing string and boolean binding values, and
runtime validation SHALL reject an array binding for any non-multi-select
parameter or any selected value outside the referenced declaration.

#### Scenario: Validate a multi-select composite binding

- **WHEN** a composite reference binds a unique string array to a multi-select
  enum declared by its referenced pack
- **THEN** the pack manifest and runtime binding are valid

#### Scenario: Reject an incompatible composite binding

- **WHEN** a composite reference binds an array to a scalar parameter or binds
  a value outside the referenced enum declaration
- **THEN** LunaPack rejects the pack before changing project files or state

### Requirement: Define typed lifecycle hooks

The `pack.yml` schema SHALL allow an optional `hooks` mapping with `preInstall`, `postInstall`, `preUpdate`, `postUpdate`, `preUninstall`, and `postUninstall` properties. Each event SHALL contain a non-empty ordered list of typed hook declarations. A `script` hook SHALL select exactly one execution form: a non-empty pack-relative `file` with a non-empty `runner`, or a non-empty external `command`; both forms MAY contain an ordered `arguments` array of strings, a non-empty `description`, and a non-empty `condition`. An `instruction` hook SHALL contain a non-empty safe pack-relative `.md` file and MAY set `templating`, which SHALL default to false, and a non-empty `condition`. The schema SHALL reject unknown events, hook types, and properties; unsafe file paths; mixed or incomplete hook variants; and the removed top-level `scripts` property. Existing pack manifests that omit both `scripts` and `hooks` SHALL remain valid.

#### Scenario: Validate mixed hooks in declared order

- **WHEN** one event declares an instruction hook followed by command-form and file-form script hooks
- **THEN** the manifest is valid and preserves all three typed declarations in their declared order

#### Scenario: Default instruction templating off

- **WHEN** an instruction hook declares a safe pack-relative `.md` file and omits `templating`
- **THEN** the manifest is valid and the hook defaults to literal Markdown handling

#### Scenario: Reject an invalid typed hook

- **WHEN** a hook mixes script and instruction properties or omits properties required by its declared type
- **THEN** the manifest is invalid

#### Scenario: Reject an unsafe hook file

- **WHEN** a script or instruction hook file is rooted or contains a parent traversal segment
- **THEN** the manifest is invalid

#### Scenario: Reject the removed scripts section

- **WHEN** a pack manifest declares the former top-level `scripts` property
- **THEN** the manifest is invalid and validation directs the author to migrate declarations into typed `hooks`

### Requirement: Define lifecycle suppression on composite references

Each composite pack reference in `pack.yml` SHALL allow an optional `disabledHooks` collection containing unique values from `preInstall`, `postInstall`, `preUpdate`, `postUpdate`, `preUninstall`, and `postUninstall`. An omitted or empty collection SHALL suppress no hook. Existing composite references without `disabledHooks` SHALL remain valid.

#### Scenario: Disable selected hooks for a referenced pack

- **WHEN** a composite reference declares `preInstall` and `postInstall` in `disabledHooks`
- **THEN** the pack manifest is valid and preserves both suppressed lifecycle types

#### Scenario: Reject an unknown lifecycle type

- **WHEN** a composite reference declares an unsupported value in `disabledHooks`
- **THEN** the pack manifest is invalid

### Requirement: Represent named sources and project script trust in version-1 configuration

The `lunapack.yml` schema SHALL require every local, Git, GitHub-derived, and OCI source entry to contain a non-empty `name`. Source names SHALL be unique within one project configuration. The schema SHALL allow a project-scoped `trust` mapping containing optional unique source-name entries, optional unique pack entries, and an optional `deny` mapping whose optional `scripts` boolean defaults to `false`. Each pack entry SHALL require a configured source name and bare pack ID without a version selector. Omitted trust, denial, source-trust, and pack-trust properties SHALL represent empty grants with scripts not denied. Existing schema version `1` SHALL be retained.

#### Scenario: Validate named sources and trust

- **WHEN** a version-1 project configuration contains uniquely named sources, distinct trusted source names, and distinct source-plus-pack-ID entries
- **THEN** the project configuration is valid

#### Scenario: Validate a named OCI source

- **WHEN** a version-1 project configuration contains a named OCI source
- **THEN** the source name participates in normal uniqueness and trust validation

#### Scenario: Validate project script denial alone

- **WHEN** a version-1 project configuration contains `trust.deny.scripts: true` without source or pack trust collections
- **THEN** the project configuration is valid and declares portable script denial

#### Scenario: Default omitted project denial off

- **WHEN** a version-1 project configuration omits `trust`, `trust.deny`, or `trust.deny.scripts`
- **THEN** the configuration is valid and does not deny scripts

#### Scenario: Reject version-specific pack trust

- **WHEN** a trusted pack entry contains an `@version` selector
- **THEN** the project configuration is invalid

#### Scenario: Reject duplicate source names

- **WHEN** two configured sources have the same ordinal name
- **THEN** the project configuration is invalid

#### Scenario: Reject pack trust without a source

- **WHEN** a trusted pack entry contains an ID but no configured source name
- **THEN** the project configuration is invalid

#### Scenario: Preserve empty trust collections

- **WHEN** a version-1 project configuration contains empty `trust.sources` and `trust.packs` collections with omitted denial
- **THEN** the project configuration is valid without a schema-version migration and does not deny scripts

### Requirement: Validate project resource-limit preferences

The version-1 `lunapack.yml` schema SHALL permit optional
`preferences.resourceLimits` with known positive-integer keys. Each project
value SHALL be no greater than its built-in default. Omission SHALL preserve
existing project configurations, and unknown resource-limit keys SHALL be
rejected.

#### Scenario: Validate a project resource-limit reduction

- **WHEN** a project preference sets a known resource limit to a positive value
  no greater than its built-in default
- **THEN** the project configuration is valid

#### Scenario: Reject a project resource-limit increase

- **WHEN** a project preference raises a resource limit above its built-in
  default
- **THEN** the project configuration is invalid

#### Scenario: Preserve configurations without resource limits

- **WHEN** a version-1 project configuration omits
  `preferences.resourceLimits`
- **THEN** the configuration remains valid without a schema-version migration

### Requirement: Define cross-platform user trust settings

LunaPack SHALL define a user-settings document at `~/.lunapack/config.yml`. It SHALL contain optional global source and source-plus-pack-ID trust entries, optional global `deny.scripts` policy, optional global `preferences.resourceLimits`, and optional local-project trust records keyed by canonical absolute project directory. A local-project record SHALL support the same grants, denial policy, resource-limit preferences, and MAY acknowledge project-scoped source and pack declarations by their exact source identities. User-owned resource-limit values SHALL be positive integers no greater than their documented finite hard ceilings. Acknowledgements SHALL contain only positive source and pack entries and SHALL not contain denial policy. Omitted denial SHALL default to `false`; omitted source and pack collections SHALL default to empty. Duplicate, incomplete, version-qualified, or unsafe project-path entries SHALL be invalid.

#### Scenario: Validate global and local-user trust

- **WHEN** user settings contain global trust and a local-project record keyed by a canonical project path
- **THEN** the settings are valid on the current operating system

#### Scenario: Validate user denial without grants

- **WHEN** global-user or project-local user settings contain `deny.scripts: true` without source or pack collections
- **THEN** the settings are valid and deny scripts in that scope

#### Scenario: Default omitted user denial off

- **WHEN** global-user or project-local user settings omit `deny.scripts`
- **THEN** scripts are not denied by that scope

#### Scenario: Reject denial in project acknowledgements

- **WHEN** a project acknowledgement contains a script-denial policy
- **THEN** the user settings are invalid

#### Scenario: Reject a relative local-project key

- **WHEN** a local-project trust record uses a relative project path
- **THEN** the user settings are invalid

#### Scenario: Validate user-owned resource-limit increases

- **WHEN** global-user or user-project settings set a known resource limit to a
  positive value within its hard ceiling
- **THEN** the user settings are valid

#### Scenario: Reject a user-owned resource limit above its hard ceiling

- **WHEN** a global-user or user-project value exceeds its documented hard
  ceiling
- **THEN** the user settings are invalid

### Requirement: Persist immutable configured-source identity for every resolved pack

The existing `lunapack-lock.yml` schema version SHALL require every resolved root and transient pack to identify its configured source by name, type, and normalized location fields. Git provenance SHALL continue to include the resolved commit. The configured-source identity used for update and trust matching SHALL exclude mutable resolution data such as a Git commit while the lock record retains that data as release provenance.

#### Scenario: Lock source identity for a local transient pack

- **WHEN** installation resolves a transient pack from a named local source
- **THEN** its lock record contains the source name, local type, normalized configured path, and pack path

#### Scenario: Lock source identity and commit for a Git pack

- **WHEN** installation resolves a pack from a named Git source
- **THEN** its lock record contains the source name, normalized URL, ref and repository path when present, plus the resolved commit

### Requirement: Define nonsecret OCI project sources

The project schema SHALL accept OCI sources with required `url`, optional
`path`, and optional nonsecret `username`, using existing source-map names.
Current-schema validation SHALL reject credentials, secrets, resolved digests,
ignore state, OCI Git refs, and unknown properties.

#### Scenario: Validate two source paths on one registry

- **WHEN** `lunapack.yml` configures `company` and `customer` as OCI sources with
  the same URL and different paths
- **THEN** schema/runtime validation accepts the independent source identities

#### Scenario: Reject credential-bearing configuration

- **WHEN** an OCI declaration contains `password`, `token`, `accessToken`,
  `refreshToken`, or credentials embedded in its URL
- **THEN** Luna rejects it without echoing the secret in validation output

### Requirement: Constrain OCI registry identity in published schemas

Published project, lock, and user-settings schemas SHALL allow only HTTPS
registry URLs without credentials, queries, or fragments. Project URLs MAY
include a safe repository prefix, while source identities and lock registry
fields SHALL contain only the origin. OCI paths and repository provenance
SHALL use lowercase valid components no longer than 255 characters.

#### Scenario: Reject insecure registry URLs

- **WHEN** a project, lock, or user-settings document uses an HTTP registry URL
  or includes URL credentials, a query, or a fragment
- **THEN** published schema validation rejects the document

### Requirement: Preserve compatible OCI schema reads

Persisted YAML compatibility reads SHALL ignore unknown properties, including
nested values handled by custom converters, as required by
[ADR-0074](../../../docs/internal/architecture/adr/0074-evolve-yaml-schemas-compatibly.md).
Recognized properties SHALL remain subject to runtime validation, and tolerant
reads SHALL NOT relax current-schema validation. Existing local/Git
configurations SHALL remain valid without migration.

#### Scenario: Ignore unknown nested properties on compatibility reads

- **WHEN** persisted YAML includes an unknown nested property handled by a
  custom converter
- **THEN** compatibility reads ignore it while recognized OCI properties
  remain subject to runtime validation

### Requirement: Extend immutable source identity with OCI

Configured-source identity schemas SHALL include OCI endpoint/path identity
for trust, lock matching, and user-local state. Immutable source identity SHALL
exclude username, credentials, resolved version, and digest. Runtime validation,
serialization, public schemas, and distributed schema references SHALL agree.

#### Scenario: Keep release resolution separate from source identity

- **WHEN** a source publishes a new version or changes its optional username
- **THEN** its configured identity remains the same while lock resolution records
  retain exact release evidence

### Requirement: Define exact OCI lock provenance

The lock schema SHALL support OCI pack provenance with source name/type,
normalized endpoint/path, repository, exact manifest version, resolved OCI
manifest digest, and content digest. Secrets and ignore state SHALL be invalid
lock properties. Existing local/Git lock records SHALL remain readable unchanged.

#### Scenario: Validate an OCI dependency lock

- **WHEN** installation resolves an OCI root and transitive OCI pack
- **THEN** each record has exact source and digest provenance without credential data

#### Scenario: Preserve a legacy lock

- **WHEN** a valid local/Git lock has no OCI fields
- **THEN** Luna accepts it without synthesizing unrelated OCI provenance

### Requirement: Separate OCI trust identity and source-ignore state

The user-settings schema SHALL add OCI identity support to
trust/acknowledgement entries. Source-ignore identities SHALL be stored in a
per-project `~/.lunapack/source-ignores.yml` sidecar keyed by canonical project,
not in `config.yml` or the published user-settings schema. An absent sidecar or
project entry SHALL mean no sources are ignored. Existing `config.yml` files
SHALL remain readable by older strict CLI readers. Shared project and lock
schemas SHALL not admit this user preference.

#### Scenario: Preserve user trust when ignoring

- **WHEN** Luna saves an ignored source for one project
- **THEN** it writes the ignore identity only to the sidecar, leaves
  `config.yml` unchanged, and preserves existing project/global trust,
  acknowledgements, and denial settings

#### Scenario: Reject portable ignore state

- **WHEN** `lunapack.yml` or `lunapack-lock.yml` contains ignored-source settings
- **THEN** schema validation rejects them as user-local state

#### Scenario: Preserve strict legacy settings readers

- **WHEN** a newer CLI records an ignored source for a project
- **THEN** the existing `config.yml` remains readable by an older strict CLI,
  while the ignore identity is read from the separate sidecar

### Requirement: Define lifecycle script policy in project configuration schema

The version-1 `lunapack.yml` JSON Schema SHALL allow optional `trust.scripts` settings with a unique list of non-empty `allowedEnvironmentVariables` and an integer `timeoutSeconds` from 1 through 1,800, inclusive. Existing version-1 documents that omit these settings SHALL remain valid without migration.

#### Scenario: Validate project lifecycle script settings

- **WHEN** a project manifest contains valid allowed-variable names and a timeout from 1 through 1,800 seconds
- **THEN** project-schema validation succeeds

#### Scenario: Validate project policy with omitted settings

- **WHEN** a version-1 project manifest omits `trust.scripts` or either optional setting
- **THEN** project-schema validation succeeds without migration

#### Scenario: Reject an invalid project timeout

- **WHEN** project configuration sets `timeoutSeconds` below 1, above 1,800, or to a non-integer value
- **THEN** project-schema validation fails

#### Scenario: Reject invalid project variable names

- **WHEN** project configuration lists an empty or duplicate variable name, or a name containing `=` or NUL
- **THEN** project-schema validation fails

### Requirement: Define lifecycle script policy in a user sidecar

The user-settings contract SHALL define `<profile>/.lunapack/lifecycle-hook-policy.yml` with optional global-user and canonical local-project policy records containing the same lifecycle script settings. The policy sidecar SHALL remain separate from `config.yml`, and invalid values SHALL be rejected before script execution.

#### Scenario: Validate global and local-project sidecar policy

- **WHEN** the sidecar contains valid global-user and canonical local-project lifecycle script settings
- **THEN** LunaPack accepts both policies in their respective scopes

#### Scenario: Preserve legacy user settings compatibility

- **WHEN** LunaPack saves lifecycle script policy for a user
- **THEN** `config.yml` remains unchanged and readable by older strict CLI readers

#### Scenario: Accept existing user settings without policy

- **WHEN** LunaPack reads an existing `config.yml` without lifecycle script settings or a sidecar that omits a policy scope
- **THEN** it accepts the existing settings without migration and uses normal defaults

#### Scenario: Reject invalid user policy before execution

- **WHEN** global-user or local-project sidecar settings contain an invalid variable name or timeout
- **THEN** LunaPack reports invalid settings and does not execute lifecycle scripts

### Requirement: Keep lifecycle script policy out of pack manifests

The `pack.yml` schema SHALL NOT accept environment allow-lists or script timeouts as pack-authored lifecycle policy. Those settings remain project or user policy.

#### Scenario: Reject pack-authored lifecycle policy

- **WHEN** a pack manifest declares an environment allow-list or timeout as lifecycle policy
- **THEN** pack-schema validation fails

### Requirement: Represent versioned project policy

The version-1 `lunapack.yml` schema SHALL allow one optional top-level
`policy` object. A present policy SHALL require integer `version: 1`, SHALL
allow `enforcement` values `report` and `block`, and SHALL default omitted
enforcement to `report`. Unknown policy properties SHALL be invalid in
current-schema validation.

#### Scenario: Validate policy with omitted defaults

- **WHEN** a version-1 project configuration contains only `policy.version: 1`
- **THEN** schema validation succeeds and policy evaluation uses report
  enforcement with no rules

#### Scenario: Validate blocking policy

- **WHEN** a policy declares version `1` and `enforcement: block`
- **THEN** schema validation succeeds

#### Scenario: Reject unsupported policy version

- **WHEN** a policy declares a version other than integer `1`
- **THEN** schema validation fails

#### Scenario: Preserve documents without policy

- **WHEN** an existing valid version-1 project configuration omits `policy`
- **THEN** schema validation succeeds without a project schema migration

### Requirement: Represent normalized source selectors

The project schema SHALL define `policy.sources.allow` and `deny` as unique
arrays of source selectors. Each selector SHALL require `type` from `local`,
`git`, or `oci`; a `local` selector MAY use only `path`, while `git` and `oci`
selectors MAY use only normalized `url` and `path` constraints. Invalid or
unsafe source locations SHALL fail schema validation.

#### Scenario: Validate a local selector

- **WHEN** a selector declares `type: local` and a safe project-relative path
- **THEN** schema validation accepts the selector

#### Scenario: Validate a remote selector

- **WHEN** a Git or OCI selector declares a valid credential-free URL and
  optional normalized path
- **THEN** schema validation accepts the selector

#### Scenario: Reject a selector field for the wrong type

- **WHEN** a local selector supplies `url` or a remote selector supplies an
  unsupported property
- **THEN** schema validation fails

#### Scenario: Reject duplicate selectors

- **WHEN** an allow or deny collection contains the same selector twice
- **THEN** schema validation fails

### Requirement: Represent Git and script policy rules

The project schema SHALL allow `policy.git.requireCommitPin` as a Boolean.
It SHALL allow `policy.scripts.allowedModes` as a non-empty, unique subset of
`prompt`, `run`, and `skip`. Omitted rule objects or properties SHALL impose no
corresponding restriction.

#### Scenario: Validate all script modes

- **WHEN** `allowedModes` contains unique supported script modes
- **THEN** schema validation succeeds

#### Scenario: Reject an empty or unknown mode list

- **WHEN** `allowedModes` is empty, duplicated, or includes another value
- **THEN** schema validation fails

#### Scenario: Default omitted Git pinning

- **WHEN** `policy.git.requireCommitPin` is omitted
- **THEN** schema validation succeeds and runtime policy does not require a
  commit ref

### Requirement: Represent exact expiring waivers

The project schema SHALL allow `policy.waivers` as unique records containing a
supported policy rule code, non-empty canonical `subject`, non-empty `reason`,
and an ISO calendar `expiresOn` value. Policy records with missing values,
unknown rule codes, duplicate complete records, or invalid dates SHALL fail
validation.

#### Scenario: Validate a scoped waiver

- **WHEN** a waiver contains a supported rule, canonical subject, reason, and
  valid calendar date
- **THEN** schema validation accepts the waiver

#### Scenario: Reject an unknown rule

- **WHEN** a waiver names a rule code outside the version-1 policy vocabulary
- **THEN** schema validation fails

#### Scenario: Reject an incomplete waiver

- **WHEN** a waiver omits subject, reason, or expiration
- **THEN** schema validation fails

### Requirement: Validate the managed-file template format opt-in

Pack manifest validation and the published `pack.yml` schema SHALL allow a
managed-file selector to declare `templateFormat: json` only when `template`
is `true`. A pack with such a selector SHALL NOT declare a parameter named
`json`. Omitting the format SHALL preserve the existing defaults.

#### Scenario: Accept a JSON template selector

- **WHEN** a managed-file selector sets `template: true` and
  `templateFormat: json`
- **THEN** the CLI and schema accept the format opt-in

#### Scenario: Reject invalid format options

- **WHEN** a managed-file selector names an unsupported format or declares a
  format without enabling template rendering
- **THEN** the CLI and schema reject the manifest

#### Scenario: Reserve the JSON namespace only in opted-in packs

- **WHEN** a pack declares a managed JSON template and a parameter named `json`
- **THEN** the CLI and schema reject the conflicting declaration
