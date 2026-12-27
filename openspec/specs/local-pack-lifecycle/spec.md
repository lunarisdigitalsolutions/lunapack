# local-pack-lifecycle Specification

## Purpose

Define installation and safe removal of versioned packs from configured local LunaPack sources.

## Requirements

### Requirement: Evaluate composite parameter binding expressions

LunaPack SHALL evaluate an active composite reference's `${{ expression }}`
parameter bindings against resolved parameters declared by the referencing
pack. A direct identifier SHALL preserve its resolved string, Boolean, enum, or
multi-select value. `iif(condition, whenTrue, whenFalse)` SHALL evaluate its
condition with the shared parameter condition grammar and return only the
selected typed branch. Nested `iif` calls and parameter identifiers SHALL be
valid branch values.

Expression bindings SHALL be resolved before prompting for the referenced
transient parameter and SHALL remain fixed composite values under existing
binding precedence. LunaPack SHALL resolve expression dependencies in a
deterministic order independent of manifest declaration order. Unknown,
unresolved, cyclic, runtime-dependent, or target-incompatible expressions SHALL
fail preflight.

#### Scenario: Pass through a renamed parameter

- **WHEN** a referencing pack resolves `frameworkName` and binds a referenced
  parameter to `${{ frameworkName }}`
- **THEN** the referenced parameter receives the same typed value without a
  second prompt

#### Scenario: Select a value from a condition

- **WHEN** `isAngular` resolves true and a referenced parameter is bound to
  `${{ iif(isAngular, "angular", "react") }}`
- **THEN** the referenced parameter resolves to `angular`

#### Scenario: Preserve a multi-select value

- **WHEN** a direct identifier expression references a resolved multi-select
  parameter compatible with the referenced declaration
- **THEN** the referenced parameter receives the ordered selection unchanged

#### Scenario: Reject a binding cycle

- **WHEN** active expression bindings depend on one another cyclically
- **THEN** LunaPack returns a non-success result before prompting or mutation

### Requirement: Apply composite-reference remapping to dependency subtrees

LunaPack SHALL apply file and directory remaps declared on an active composite reference to managed files owned by the referenced pack and every pack reachable through that reference. A remap declared on a nearer active reference SHALL override an overlapping remap inherited from an ancestor reference. Command-line remaps SHALL take precedence over requested-root project remaps, which SHALL take precedence over top-level project remaps, which SHALL take precedence over composite-reference remaps. Exact file mappings SHALL retain precedence over directory mappings within each source. Conflicting mappings at the same graph depth for a pack reached through multiple active references SHALL fail preflight. Effective targets, `@ignore`, lock retention, ownership checks, and dry-run reporting SHALL otherwise follow existing remapping behavior, and reported remaps SHALL identify their composite pack and reference origin.

#### Scenario: Remap a referenced pack target

- **WHEN** a composite reference remaps a directory managed by its referenced pack
- **THEN** LunaPack installs the referenced pack's matching files beneath the remapped directory

#### Scenario: Cascade a remap through descendants

- **WHEN** an active composite reference remaps a target also managed by a transitive descendant
- **THEN** LunaPack applies that remap to the descendant unless a nearer reference overrides it

#### Scenario: Prefer the nearest composite remap

- **WHEN** an ancestor and a nearer composite reference declare overlapping remaps for a descendant
- **THEN** LunaPack uses the nearer reference's mapping

#### Scenario: Preserve consumer remap authority

- **WHEN** a command-line, requested-root, or top-level project remap overlaps a composite-reference remap
- **THEN** LunaPack uses the highest-precedence consumer remap

#### Scenario: Reject ambiguous same-depth remaps

- **WHEN** a pack is reached through multiple active references at the same depth with conflicting applicable remaps
- **THEN** LunaPack returns a non-success result before changing project files or state

#### Scenario: Ignore a composite subtree target

- **WHEN** a composite reference maps a target to `@ignore`
- **THEN** LunaPack omits matching files in that reference's dependency subtree unless a higher-precedence mapping retains them

### Requirement: Evaluate lifecycle runtime-state conditions

LunaPack SHALL evaluate `scriptsSkipped()` and `previousScriptState()` only for lifecycle-hook conditions. `scriptsSkipped()` SHALL be true when scripts are suppressed for the whole invocation by the effective script mode or an applicable trust-policy denial, and false when scripts are merely absent, disabled, excluded by individual conditions, or declined individually. `previousScriptState()` SHALL inspect the nearest earlier script declaration in the same pack and lifecycle event and SHALL return `none` when none exists, `ignored` when its condition was false, `skipped` when whole-invocation suppression or an individual authorization decline prevented execution, `cancelled` when execution was cancelled, `succeeded` after successful execution, or `failed` after unsuccessful execution. State SHALL not cross pack or lifecycle-event boundaries.

LunaPack SHALL preserve manifest order while evaluating runtime-state conditions. It SHALL authorize every script that may become applicable before processing the first hook, then evaluate runtime-dependent inclusion when each declaration is reached. A failed or cancelled script SHALL retain existing abort and rollback behavior, so no later hook is processed. A dry run SHALL validate runtime-dependent declarations and report them as conditional without assuming a previous execution result.

#### Scenario: Show instructions when scripts are globally skipped

- **WHEN** an instruction condition is `scriptsSkipped()` and scripts are suppressed by effective script mode or trust policy
- **THEN** LunaPack processes the instruction without executing a script

#### Scenario: Do not infer global skip from an ignored script

- **WHEN** every script declaration is excluded by its own false condition and no invocation-wide suppression applies
- **THEN** `scriptsSkipped()` evaluates to false

#### Scenario: React to an ignored previous script

- **WHEN** a script condition is false and the following instruction condition compares `previousScriptState()` with `ignored`
- **THEN** LunaPack processes the instruction

#### Scenario: React to an individually skipped script

- **WHEN** a user declines an individual script and the following instruction condition compares `previousScriptState()` with `skipped`
- **THEN** LunaPack processes the instruction while `scriptsSkipped()` remains false

#### Scenario: Return none before any script

- **WHEN** a hook condition calls `previousScriptState()` before any earlier script declaration in the same pack and event
- **THEN** the function returns `none`

#### Scenario: Keep state local to an event

- **WHEN** a pack begins a lifecycle event after a script ran in another pack or event
- **THEN** `previousScriptState()` returns `none` until a script declaration is reached in the current pack and event

#### Scenario: Authorize a runtime-dependent script before processing

- **WHEN** a script condition depends on `previousScriptState()`
- **THEN** LunaPack obtains any required authorization before processing the event and executes the script only if its condition is true when reached

#### Scenario: Preserve abort after script failure

- **WHEN** an executed script fails and a later hook tests for `failed`
- **THEN** LunaPack aborts and applies existing rollback behavior without processing the later hook

#### Scenario: Preview a runtime-dependent hook

- **WHEN** a dry run encounters a hook whose condition depends on `previousScriptState()`
- **THEN** LunaPack validates and reports the hook as runtime-conditional without claiming it will run

### Requirement: Audit installed link ownership

`luna audit` SHALL evaluate every installed link target against its locked effective path and SHA-256 digest and SHALL report missing, locally modified, and ownership-conflicting files. Audit SHALL not mutate project files, configuration, or lock state.

#### Scenario: Report a locally modified linked file

- **WHEN** an installed link target's current digest differs from its locked digest
- **THEN** `luna audit` identifies the link and modified target without changing it

#### Scenario: Report a missing linked file

- **WHEN** an installed link target no longer exists
- **THEN** `luna audit` identifies the link and missing target without recreating it

### Requirement: Uninstall links with digest protection

`luna uninstall <name>` SHALL remove an installed link's definition, unchanged exclusively owned targets, and resolved lock record atomically. If any owned target differs from its recorded digest, LunaPack SHALL preserve every file, definition, and lock state and SHALL return a non-success result. Uninstalling a link SHALL not affect unrelated packs or links.

#### Scenario: Uninstall an unchanged link

- **WHEN** every target owned by an installed link matches its locked digest
- **THEN** LunaPack removes those targets, the link definition, and its lock record atomically

#### Scenario: Preserve a modified link installation

- **WHEN** any target owned by an installed link differs from its locked digest
- **THEN** LunaPack returns a non-success result and preserves all managed files, configuration, and lock state

### Requirement: Resolve composite pack references from configured sources

LunaPack SHALL recursively resolve every composite pack reference from the
local, Git, and OCI sources configured in the consuming project's
`lunapack.yml`. Each composite reference SHALL resolve the declared ID and exact
version using the same source-precedence rules as direct installation. A
reference MAY declare a parameter condition. After graph-wide parameters
resolve, LunaPack SHALL omit false references and descendants reachable only
through them from managed files, hooks, ownership, lock state, and external-source
requirements. Pack-local aliases SHALL not be inherited or used for pack
discovery.

#### Scenario: Install a composite pack from configured sources

- **WHEN** a user installs a composite pack whose referenced packs are present in configured sources
- **THEN** LunaPack resolves and installs the composite pack, all references, their used external-source requirements, and their managed files

#### Scenario: Resolve a composite reference from the earliest configured source

- **WHEN** equal ID-and-version composite candidates exist in multiple configured sources
- **THEN** LunaPack selects the candidate from the earliest configured source

#### Scenario: Resolve a Git-sourced composite reference

- **WHEN** a Git-sourced composite pack references an exact pack version available from configured Git or local sources
- **THEN** LunaPack resolves that reference using the same configured-source precedence as a direct installation

#### Scenario: Keep pack aliases scoped

- **WHEN** two packs in one graph use the same alias for different external-source fingerprints
- **THEN** LunaPack resolves each alias only within its declaring pack

#### Scenario: Refuse a missing composite reference

- **WHEN** a composite pack references an ID and version absent from configured sources
- **THEN** LunaPack returns a non-success result without changing project files, configuration, or lock state

#### Scenario: Omit a conditional composite reference

- **WHEN** a composite reference condition evaluates to false
- **THEN** LunaPack omits that pack and dependencies reachable only through it, including their pack-defined external-source requirements

#### Scenario: Resolve an OCI dependency without catalog access

- **WHEN** a composite references a known OCI pack ID/version that its scoped
  credentials can read but cannot enumerate
- **THEN** Luna queries that repository directly and applies normal graph validation

### Requirement: Consume OCI packs through the existing lifecycle

Validated OCI content SHALL use the normal pack installation/update pipeline,
including managed-file strategies, parameters, templates, references, remapping,
ownership, atomic project-state updates, and script trust/denial. OCI transport
SHALL NOT bypass validation or execute scripts during discovery, inspection,
download, extraction, or publication.

#### Scenario: Install an OCI pack normally

- **WHEN** `luna install dotnet-project` selects a compatible OCI release
- **THEN** Luna validates its extracted directory and applies the normal lifecycle,
  persisting normal ownership and OCI source provenance

#### Scenario: Deny untrusted OCI scripts

- **WHEN** an OCI pack contains lifecycle scripts without effective trust
- **THEN** the existing trust decision remains required before script execution

### Requirement: Preview OCI changes without project mutation

OCI dry runs SHALL resolve, authenticate if needed, retrieve, and validate
current content to produce the normal plan without changing managed files,
project configuration, lock state, or executing scripts. Successful interactive
authentication SHALL still follow secure credential-persistence behavior.

#### Scenario: Dry-run a private pack

- **WHEN** a user dry-runs installation of an accessible private OCI pack
- **THEN** Luna reports its normal managed-file/lifecycle plan without modifying
  project state or executing its hooks

### Requirement: Detect and apply OCI updates with exact provenance

Online outdated/update operations SHALL query OCI versions and preserve normal
semantic-version and locked-source behavior. Updates SHALL materialize the
selected manifest digest consistently. Digest drift at an already locked
version SHALL be reported as an integrity/immutability violation, not silently
installed as the same release.

#### Scenario: Update to a second release

- **WHEN** installed `backend` version `1.0.0` has accessible OCI version `1.1.0`
- **THEN** outdated reports it and update applies `1.1.0` through the normal
  lifecycle while recording the new digest

#### Scenario: Detect a moved version tag

- **WHEN** an online check sees a locked version tag resolve to a different digest
- **THEN** Luna reports changed immutable release evidence without silently
  replacing locked content

### Requirement: Report OCI offline limits without false freshness

Offline operations SHALL not contact OCI registries or create a persistent OCI
cache. Audit and safe uninstall SHALL use existing local ownership/lock evidence
where sufficient. An offline update check SHALL identify OCI releases as
unchecked rather than asserting no updates are available; operations needing
unavailable remote content SHALL fail clearly.

#### Scenario: Check updates offline

- **WHEN** `luna outdated --offline` includes installed OCI packs
- **THEN** Luna reports their remote version state as unchecked without querying
  a registry or declaring them current

### Requirement: Preserve project state after required-source failure

Authentication, ignore conflicts, integrity errors, or availability failure in
a required OCI root, dependency, or external source SHALL fail the affected
operation before mutation. Optional-source failures SHALL not block unrelated
resolvable operations. Existing transactional semantics SHALL apply to the
whole requested graph.

#### Scenario: Fail a required private dependency

- **WHEN** a root is accessible but its required dependency's locked source cannot
  authenticate
- **THEN** installation/update returns nonzero and preserves all previous managed
  files, configuration, and lock records

### Requirement: Install and update Git-sourced packs transactionally

LunaPack SHALL resolve every pack source and used external source, select immutable commits, resolve all managed-file selections, and validate the complete operation before mutating managed files, `lunapack.yml`, or `lunapack-lock.yml`. Installation and update SHALL commit approved source additions, managed-file changes, and lock state as one transaction. A rejection, cancellation, Git failure, empty required selection, unsafe path, target conflict, or state-write failure SHALL leave configuration, managed files, and lock state unchanged. When direct atomic replacement is unavailable, LunaPack SHALL use backups and best-effort rollback that never intentionally leaves managed files without ownership records.

#### Scenario: Refuse a failed Git-source installation

- **WHEN** a selected pack or required external source cannot be materialized at its resolved commit
- **THEN** LunaPack returns a non-success result without changing managed files, `lunapack.yml`, or `lunapack-lock.yml`

#### Scenario: Update a Git-sourced root pack

- **WHEN** a user updates an installed root pack and a higher version is available from its configured Git source
- **THEN** LunaPack applies the selected version and persists its pack and external-source resolution evidence with the updated lock state

#### Scenario: Roll back an approved source after a target conflict

- **WHEN** an install approves a missing external source but later preflight detects a managed-target conflict
- **THEN** LunaPack does not retain the source, files, or proposed lock state

### Requirement: Reject invalid composite graphs before installation

LunaPack SHALL reject a composite graph that contains a dependency cycle, resolves the same pack ID to conflicting versions, or declares managed targets that conflict with another pack in the graph or existing unowned project files. LunaPack SHALL validate the complete graph before writing managed files or persisting project state.

#### Scenario: Refuse a composite dependency cycle

- **WHEN** composite references form a direct or transitive cycle
- **THEN** LunaPack returns a non-success result without changing project files, configuration, or lock state

#### Scenario: Refuse conflicting target ownership

- **WHEN** two packs in a resolved composite graph declare the same target path
- **THEN** LunaPack returns a non-success result without changing project files, configuration, or lock state

### Requirement: Discover and install bundled managed-file packs

LunaPack SHALL provide versioned `dotnet-gitignore`, `dotnet-sdk-10`,
`repository-editorconfig`, `dotnet-csharp-editorconfig`, `dotnet-csharpier`,
`dotnet-build-config`, `dotnet-central-package-management`, and `docs-madr-template`
managed-file packs in the repository's local pack source. It SHALL also provide
the `dotnet-editorconfig` and `dotnet-project` composite packs with exact
references to their component packs.

The `luna install <pack-id>` command SHALL discover each bundled pack from configured local sources, create each declared target when it does not already exist, and record the pack identity, resolved version, source, managed target paths, and installed content digests in `lunapack-lock.yml`.

#### Scenario: Install a single-file bundled pack from a configured local source

- **WHEN** a user initializes an otherwise empty project, adds the repository local pack source, and runs `luna install dotnet-editorconfig`
- **THEN** the project contains the pack's `.editorconfig` content and `lunapack.yml` records the installed pack and managed file

#### Scenario: Install the .NET project profile

- **WHEN** a user installs `dotnet-project` into a project where both component targets are absent
- **THEN** LunaPack creates `Directory.Build.props` through `dotnet-build-config`, creates `Directory.Packages.props` through `dotnet-central-package-management`, and records the composite and both component owners

#### Scenario: Install a documentation template into an existing directory

- **WHEN** a user creates `docs/adr`, configures the repository local source, and runs `luna install docs-madr-template`
- **THEN** LunaPack creates `docs/adr/template.md` and records it as the pack's managed file

#### Scenario: Refuse an unknown or unavailable pack

- **WHEN** a user installs a pack that is not present in configured local sources
- **THEN** LunaPack returns a non-success result and does not change project files, configuration, or lock state

#### Scenario: Refuse to overwrite an existing target

- **WHEN** installation would write a declared target that already exists and is not recorded as managed by the same pack
- **THEN** LunaPack preserves the existing file, does not record the pack, and returns a non-success result

#### Scenario: Refuse duplicate installation

- **WHEN** a user installs a bundled pack after it is already recorded as a requested root pack
- **THEN** LunaPack leaves the project unchanged and returns a non-success result

### Requirement: Update installed root packs

LunaPack SHALL accept `luna update <pack-id>@<version>` to update an installed requested root to an available explicit semantic version, and `luna update <pack-id>` to update that root to the highest available semantic version from the configured sources. `luna update` without a pack reference SHALL update every installed requested root with a newer available version or changed selected external-source content. Candidate selection SHALL use existing semantic-version precedence and configured-source precedence rules.

An update SHALL resolve the complete requested-root graph before mutation, including changed external source requirements and current commits for symbolic refs. It SHALL apply added, changed, and removed managed targets, including changed glob membership, then persist the selected root request and complete resolved lock graph together. A pack MAY update its externally sourced files while its version remains unchanged. Removed source requirements SHALL be removed from lock consumers but their workspace source entries SHALL remain configured without cleanup prompts or suggestions. The command SHALL report a non-success result without mutation when the requested root is not installed, the requested explicit version is unavailable, source approval or graph resolution fails, configuration drift is unaccepted, preflight fails, or a target strategy cannot be applied. A pack whose version and selected source content are current SHALL remain unchanged and be reported as current.

#### Scenario: Update a named pack to its latest version

- **WHEN** a user runs `luna update dotnet-sdk-10` and a newer release exists
- **THEN** LunaPack applies the selected release's managed-file strategies and
  records the newest resolved version and target hashes

#### Scenario: Update a named pack to an explicit available version

- **WHEN** a user runs `luna update dotnet-sdk-10@1.2.0` for an installed root and that version is available
- **THEN** LunaPack installs that exact selected version and persists it as the root request

#### Scenario: Update external content without a pack version change

- **WHEN** a symbolic external source ref resolves to a new commit and one or more selected files or glob members changed
- **THEN** LunaPack plans and applies those managed-file additions, changes, and removals while retaining the pack version

#### Scenario: Retain an unused configured source after update

- **WHEN** the updated graph no longer requires a previously consumed workspace source
- **THEN** LunaPack removes its lock consumers and keeps the source in `lunapack.yml` without cleanup guidance

#### Scenario: Reject an update for an uninstalled root

- **WHEN** a user runs `luna update unknown-pack`
- **THEN** LunaPack returns a non-success result without changing project files or state

#### Scenario: Update all available installed roots

- **WHEN** a user runs `luna update` and multiple installed requested roots have newer versions or changed selected external content
- **THEN** LunaPack updates each eligible root and reports its selected version and source-content changes

### Requirement: Report outdated installed packs

LunaPack SHALL accept `luna outdated` and list every installed requested root whose highest available configured-source version has greater semantic-version precedence or whose selected external-source files differ from locked content. It SHALL inspect dependency versions, current external symbolic refs, selected-file content, added or removed glob matches, missing configured fingerprints, and source configuration drift. A moved external ref SHALL not make a pack outdated when the selected file set and content hashes are unchanged. `--offline` SHALL use available cache and lock evidence, SHALL not contact remotes, and SHALL state that remote refs were not checked. Each result SHALL include the pack ID, current version, available version, and reason. When no requested root is outdated, the command SHALL report that no updates are available and leave the project unchanged.

#### Scenario: List available updates

- **WHEN** an installed root is at `1.0.0` and configured sources contain `1.1.0`
- **THEN** `luna outdated` reports that root with current version `1.0.0`, latest version `1.1.0`, and reason `pack update`

#### Scenario: Report changed external content

- **WHEN** a pack version is unchanged but a selected external file differs at the current resolved ref
- **THEN** `luna outdated` reports that pack with reason `external source changed`

#### Scenario: Ignore an irrelevant ref movement

- **WHEN** an external ref resolves to a new commit but every selected file and glob membership remains unchanged
- **THEN** `luna outdated` does not classify the pack as outdated for that source movement

#### Scenario: Check outdated state offline

- **WHEN** a user runs `luna outdated --offline`
- **THEN** LunaPack uses cache and lock information and reports that remote refs were not checked

### Requirement: Report outdated links

`luna outdated` SHALL evaluate installed links in addition to requested root
packs. A link SHALL be outdated when its definition digest, selected file digest,
selection, or mapped target changes. Each result SHALL identify the link name and
reasons. A Git source resolving to a different commit SHALL not by itself make a
link outdated.

#### Scenario: Report a newly matching file

- **WHEN** a file added to a source now matches an installed link include and is not excluded
- **THEN** `luna outdated` reports that link with an added-file reason

#### Scenario: Omit a content-equivalent new commit

- **WHEN** an installed Git link resolves to a different commit but its definition and complete selected-file result are unchanged
- **THEN** `luna outdated` does not report that link

### Requirement: Preview and confirm package changes

LunaPack SHALL accept `--dry-run` on every form of `luna install` and `luna update` that names no link. Before planning, a dry run SHALL prompt for every consumer-configurable graph parameter and offer declared defaults unless the user passes `--skip-parameters`. The skip option SHALL be valid only with `--dry-run`, SHALL conflict with `--prompt-parameters`, and SHALL suppress prompts without disabling declared defaults, variables, composite bindings, explicit parameter values, or required-parameter validation. The dry run SHALL then perform dependency, source mapping, source resolution, selection, and target preflight; report reused source mappings, proposed source additions, whether approval would be required, selected pack versions, and each planned target action; and SHALL not prompt for final approval or modify project files, `lunapack.yml`, or `lunapack-lock.yml`.

LunaPack SHALL accept `--prompt` on `luna update` without a pack reference. It SHALL show each eligible pack and newest version or external-content reason, request confirmation before that pack's update, update only confirmed packs, and leave declined packs unchanged.

LunaPack SHALL accept explicit parameter values, project-variable controls, and
target remappings during update where their installation semantics remain
valid. `--parameter`, `--no-variables`, and repeatable `--skip-variable` SHALL
use installation precedence and validation for named and update-all operations.
Repeatable `--remap-directory` and `--remap-file` SHALL require exactly one pack
reference and SHALL override retained lock targets for that update. `--save-remap`
SHALL require a provided remapping and SHALL persist it on the selected root.
Update SHALL retain the installed destination and SHALL not provide adoption.

#### Scenario: Preview an install

- **WHEN** a user runs `luna install dotnet-sdk-10 --dry-run` for a graph requiring a missing external source
- **THEN** LunaPack reports the proposed source addition and file actions without prompting or modifying files or state

#### Scenario: Preview an update

- **WHEN** a user runs `luna update dotnet-sdk-10 --dry-run`
- **THEN** LunaPack reports source mappings, source additions, version changes, and file additions, removals, and strategy-driven changes without modifying files or state

#### Scenario: Choose conditional content before a dry run

- **WHEN** an install or update dry run resolves optional parameters used by conditions
- **THEN** LunaPack prompts for those parameters before source and lifecycle planning and previews the branches selected by the answers

#### Scenario: Skip parameter prompts during a dry run

- **WHEN** a user runs an install or update dry run with `--skip-parameters`
  and available defaults and explicit values resolve every required parameter
- **THEN** LunaPack plans the selected conditional content without requesting
  parameter input or modifying files or state

#### Scenario: Reject unresolved required parameters when prompts are skipped

- **WHEN** a dry run uses `--skip-parameters` and a required parameter has no
  default, variable, composite binding, or explicit value
- **THEN** LunaPack fails preflight without requesting parameter input

#### Scenario: Reject an active conditionally required parameter

- **WHEN** an update uses `--skip-parameters` and a parameter's `requiredWhen`
  condition is true without an explicit, variable, composite, or default value
- **THEN** LunaPack fails preflight without requesting parameter input

#### Scenario: Override update parameters without selected project variables

- **WHEN** a user updates with explicit `--parameter` values and
  `--no-variables` or repeatable `--skip-variable` controls
- **THEN** LunaPack resolves the update graph with installation precedence and
  applies the selected conditional content

#### Scenario: Save a target remapping during a named update

- **WHEN** a user updates one named root with `--remap-file` or
  `--remap-directory` and `--save-remap`
- **THEN** LunaPack relocates matching managed targets transactionally and
  persists the mapping on that root

#### Scenario: Confirm updates individually

- **WHEN** a user runs `luna update --prompt` and declines one of two
  available updates
- **THEN** LunaPack updates the confirmed pack and leaves the declined pack's
  files and state unchanged

### Requirement: Resolve and approve graph-wide external source requirements

Before installation or update mutation, LunaPack SHALL collect only external source declarations referenced by managed files in the complete resolved pack graph, canonicalize them, group equivalent requirements by fingerprint, and match each group against workspace sources. An existing fingerprint match SHALL be reused under its authoritative workspace identifier without approval even when pack aliases differ. Each missing fingerprint SHALL propose one identifier from its pack aliases. If that identifier is occupied by another fingerprint, an interactive command SHALL continue requesting a valid unused identifier or permit cancellation. LunaPack SHALL present all conflict-free missing sources in one sanitized approval prompt with repository identity, canonical ref, base path, description when present, requiring packs and aliases, and file-entry count. Approval SHALL default to no and SHALL be all or nothing.

#### Scenario: Reuse an existing workspace source

- **WHEN** a pack alias normalizes to the fingerprint of a configured workspace source under a different identifier
- **THEN** LunaPack maps the alias to the existing identifier without adding a source or requesting approval

#### Scenario: Deduplicate requirements across dependencies

- **WHEN** multiple packs declare equivalent source fingerprints under different aliases
- **THEN** LunaPack presents at most one source addition and records each pack alias mapping to the same workspace identifier

#### Scenario: Ignore an unused source declaration

- **WHEN** a selected pack declares an external source that no managed file references
- **THEN** LunaPack does not resolve, approve, configure, or lock that declaration

#### Scenario: Reject combined source approval

- **WHEN** a user declines the combined missing-source prompt
- **THEN** LunaPack returns a non-success result without changing configuration, managed files, or lock state

#### Scenario: Resolve an identifier conflict interactively

- **WHEN** a proposed source identifier belongs to a different configured fingerprint and interaction is available
- **THEN** LunaPack displays sanitized existing and required identities and continues prompting until the user supplies a valid unused identifier or cancels

#### Scenario: Fail when interaction is unavailable

- **WHEN** a missing source requires approval or identifier conflict resolution and interaction is unavailable
- **THEN** LunaPack returns a non-success result with a complete manual `luna sources add` command and leaves project state unchanged

#### Scenario: Accept conflict-free sources non-interactively

- **WHEN** a user supplies `--accept-sources` and every missing source has a valid available proposed identifier
- **THEN** LunaPack approves those additions without bypassing validation, path safety, script trust, authentication constraints, or transactionality

#### Scenario: Reject a non-interactive identifier conflict

- **WHEN** a user supplies `--accept-sources` but a proposed identifier is occupied by a different fingerprint
- **THEN** LunaPack returns a non-success result and requires the source to be configured explicitly under another identifier

### Requirement: Install external selections under pack ownership

For an approved and resolved external source, LunaPack SHALL expand a declared single file, recursive directory, or glob below the normalized source root, apply exclusions after primary selection, and preserve relative paths below the selection root under the declared target. When flattening is enabled, LunaPack SHALL map each selected file to its basename and reject duplicate target names. Empty required selections and source or target paths that escape their approved roots SHALL fail preflight. Every resulting target SHALL use existing conflict, strategy, remapping, template, local-modification, update, and uninstall rules and SHALL remain owned by the declaring pack rather than the external source.

#### Scenario: Install a recursive external directory

- **WHEN** a pack selects an external directory and the graph's sources are approved and resolved
- **THEN** LunaPack recursively installs its files below the target while recording the declaring pack as owner

#### Scenario: Apply exclusions after glob matching

- **WHEN** an external glob matches files also matched by one or more exclusions
- **THEN** LunaPack removes excluded files from the planned selection before target mapping

#### Scenario: Reject a flattened collision

- **WHEN** flattening maps two selected external files to the same target basename
- **THEN** LunaPack returns a non-success result before changing project state

#### Scenario: Reject a pattern with no files

- **WHEN** a required external file, directory, or glob resolves to no files
- **THEN** LunaPack identifies the selector and source and returns a non-success result without changing project state

### Requirement: Detect external source drift and audit provenance

LunaPack SHALL compare each locked external fingerprint with the current authoritative workspace source before update. A changed repository, canonical ref, or base path SHALL be reported as configuration drift and SHALL block automatic update unless a separate explicit source-identity acceptance workflow authorizes it. `luna audit` SHALL report each external source's owning pack and version, pack alias, workspace identifier, sanitized fingerprint components, canonical requested ref, resolved commit, managed source and target paths, and local modification status. Audit SHALL detect missing workspace sources, duplicate fingerprints, fingerprint mismatches, configuration drift, missing resolved commits, missing source paths, missing or locally modified targets, and content-hash drift.

#### Scenario: Block drifted source configuration

- **WHEN** a configured workspace source no longer matches the fingerprint recorded for an installed pack
- **THEN** update reports locked and configured source identities and returns a non-success result without changing state

#### Scenario: Audit external file provenance

- **WHEN** a user audits a pack with externally sourced files
- **THEN** LunaPack displays pack ownership, alias mapping, workspace source, canonical ref, resolved commit, paths, hashes, and status

### Requirement: Apply managed-file update strategies

Each `managedFiles` entry in `pack.yml` SHALL support an optional `strategy`
with a `type` and `method`. An omitted strategy SHALL behave as `copy` with
`overwrite` for compatibility with existing manifests. `copy` SHALL accept
`overwrite`, `fail-if-exists`, `skip-if-exists`, and `backup-and-overwrite`.
`merge` SHALL accept `lines`, `section`, and `json`. Invalid strategy
combinations SHALL make a manifest invalid before project mutation.

During an update, LunaPack SHALL compare the prior resolved target set with the
new resolved target set. It SHALL add new targets, apply the selected strategy
to retained targets whose source content changes, and remove targets no longer
owned by the resolved graph only when their current digest matches the previous
lock-file digest. Strategy selection SHALL apply to retained targets even when
their current hash differs from the hash recorded in the prior lock file.
LunaPack SHALL persist hashes of the resulting target content after a successful
update and SHALL restore all changed targets and state if the update cannot
complete.

When an obsolete target differs from its previous lock-file digest, LunaPack
SHALL preserve the target by default, warn that it was retained, and omit its
stale ownership from the next lock file. `luna update --remove-modified` SHALL
explicitly allow deletion of modified obsolete targets and SHALL affect no
target still owned by the new resolved graph. The dry-run SHALL identify both
preserved modified targets and modified targets selected for deletion by the
override.

Before deleting an obsolete target, LunaPack SHALL verify that its current
content still matches the content observed during planning. If the target
changes after planning, LunaPack SHALL fail the update and roll back the
operation without deleting that changed content.

When multiple prior merge owners share an effective target, LunaPack SHALL
treat that path as one removal unit. A target still planned by any owner SHALL
not be removed. Otherwise, LunaPack SHALL remove it at most once and only when
its content matches the lock-file digest recorded by every prior owner.

For `copy`, `overwrite` SHALL replace a target; `fail-if-exists` SHALL fail if
the target exists; `skip-if-exists` SHALL retain an existing target; and
`backup-and-overwrite` SHALL rename the existing target with a unique numeric
suffix before replacement. When a `copy` target exists and LunaPack does not
manage it, at installation or when an update adds the target, `skip-if-exists`
SHALL leave the target unchanged, report it as skipped in the normal output
and in a dry run, and record no managed-file entry for it, so no later update
or uninstall overwrites or deletes it. With `--adopt-existing`, a
`skip-if-exists` target whose content exactly matches the rendered content
SHALL be adopted instead. Every other `copy` method SHALL keep rejecting an
existing unmanaged target before changing project files or state. A target
managed by another pack or a link SHALL be rejected for every `copy` method.
For `merge`, `lines` SHALL append source lines not
already present in the target; `section` SHALL use the source first and last
lines as markers, append the source when markers are absent, or replace the
marked destination section when present; and `json` SHALL merge a source JSON
object or array into a same-kind target without removing target entries. For
arrays, it SHALL retain destination order and append only source elements that
are not structurally equal to an existing destination element.

#### Scenario: Update a copy-overwrite target

- **WHEN** an updated pack declares `copy/overwrite` for an existing target
- **THEN** LunaPack replaces that target with the updated source content and
  records its resulting hash

#### Scenario: Skip an existing unmanaged target at installation

- **WHEN** a pack declares `copy/skip-if-exists` for a target that exists and
  that LunaPack does not manage
- **THEN** LunaPack installs the pack, leaves the target byte for byte
  unchanged, reports the skipped target, and records no managed-file entry for
  it

#### Scenario: Keep a skipped target on uninstall

- **WHEN** a user uninstalls a pack whose `copy/skip-if-exists` target was
  skipped at installation
- **THEN** LunaPack leaves that target in place

#### Scenario: Reject an existing unmanaged target for other copy methods

- **WHEN** a pack declares `copy` with `overwrite`, `fail-if-exists`, or
  `backup-and-overwrite` for a target that exists and that LunaPack does not
  manage
- **THEN** LunaPack returns a non-success result without changing project
  files or state

#### Scenario: Merge new ignore lines

- **WHEN** an updated pack declares `merge/lines` and the target already
  contains some source lines
- **THEN** LunaPack appends only source lines absent from the target

#### Scenario: Replace a marked section

- **WHEN** an updated pack declares `merge/section` and the destination
  contains the source's first and last lines as markers
- **THEN** LunaPack replaces the content between and including those markers with
  the source section

#### Scenario: Merge JSON values without removal

- **WHEN** an updated pack declares `merge/json` for matching JSON object
  targets
- **THEN** LunaPack adds source properties and overwrites colliding property
  values without removing destination properties

#### Scenario: Merge JSON array values without duplicates

- **WHEN** an updated pack declares `merge/json` for matching JSON array
  targets with overlapping entries
- **THEN** LunaPack preserves destination order and appends only source entries
  that are not structurally equal to destination entries

#### Scenario: Remove a target absent from the new release

- **WHEN** an updated resolved graph no longer owns a target recorded by the
  prior resolved graph and the target matches its locked digest
- **THEN** LunaPack removes that target and its lock-file record

#### Scenario: Preserve a locally modified obsolete target

- **WHEN** an updated resolved graph no longer owns a target and its current
  digest differs from the prior lock-file digest
- **THEN** LunaPack retains the file, warns, and removes its stale lock
  ownership while completing the update

#### Scenario: Delete a modified obsolete target with the override

- **WHEN** a user runs `luna update --remove-modified` and an obsolete target
  differs from its prior lock-file digest
- **THEN** LunaPack deletes the target and removes its lock-file record

#### Scenario: Remove stale ownership when an obsolete target is already missing

- **WHEN** an updated resolved graph no longer owns a target and the target is
  already absent
- **THEN** LunaPack completes the update and removes the stale lock-file record

#### Scenario: Preview obsolete-target preservation

- **WHEN** a user dry-runs an update that encounters a modified obsolete target
- **THEN** LunaPack reports that the target will be preserved without modifying
  project files or state

#### Scenario: Preview modified-target deletion with the override

- **WHEN** a user dry-runs `luna update --remove-modified` and an obsolete
  target differs from its prior lock-file digest
- **THEN** LunaPack reports that the target will be deleted without modifying
  project files or state

#### Scenario: Keep a target shared with a remaining owner

- **WHEN** an update removes one prior merge owner but another planned owner
  still uses the same effective target
- **THEN** LunaPack retains the target and records the remaining ownership

#### Scenario: Preserve a modified target shared by merge owners

- **WHEN** an update removes every prior merge owner of a shared target and its
  current digest does not match every prior owner's locked digest
- **THEN** LunaPack preserves the target once, warns once, and removes stale
  ownership

#### Scenario: Revalidate an obsolete target before deletion

- **WHEN** an obsolete target changes after planning but before transaction
  deletion
- **THEN** LunaPack fails the update, preserves the changed target, and rolls
  back other managed-file and state changes

### Requirement: Select a cataloged version for installation

LunaPack SHALL accept one or more `luna install <pack-id>` or `luna install
<pack-id>@<version>` references. For packs that are not already installed,
it SHALL resolve root pack candidates from the configured source catalog.
Without an explicit version, LunaPack SHALL select
the highest available semantic version according to Semantic Versioning
precedence. With an explicit version, LunaPack SHALL select that available
version. When candidates have equal version precedence, LunaPack SHALL select
the candidate from the earliest configured source. LunaPack SHALL record an
explicit root version request in `lunapack.yml` when one was supplied and SHALL
record all selected exact versions in `lunapack-lock.yml`. `luna install` SHALL
also accept `--dry-run` and report its resolved version and planned target
actions without mutation.

#### Scenario: Install an explicit version

- **WHEN** a configured local source catalogs multiple versions of a pack and a user runs `luna install <pack-id>@<version>` for one available version
- **THEN** LunaPack installs that version, records the root request in `lunapack.yml`, and records the selected version in `lunapack-lock.yml`

#### Scenario: Install the latest available version

- **WHEN** a configured local source catalogs multiple versions of a pack and a user runs `luna install <pack-id>` without a version
- **THEN** LunaPack installs the highest available version and records that selection in `lunapack-lock.yml`

#### Scenario: Reject an unavailable requested version

- **WHEN** a user requests a package version that is absent from the configured source catalog
- **THEN** LunaPack returns a non-success result, suggests the latest available
  version when the pack exists, and does not change project files,
  configuration, or lock state

#### Scenario: Skip an installed root in a multi-reference installation

- **WHEN** a user supplies an already installed requested root and another root
  to one `luna install` invocation
- **THEN** LunaPack warns that the installed root was skipped and continues
  processing the remaining references

#### Scenario: Prefer the earliest configured source for equal versions

- **WHEN** multiple configured sources provide the same package ID and version
- **THEN** LunaPack installs the candidate from the earliest configured source

#### Scenario: Preview a selected installation version

- **WHEN** a user runs `luna install <pack-id> --dry-run`
- **THEN** LunaPack reports the selected latest version and planned target actions
  without changing project files, configuration, or lock state

### Requirement: Safely uninstall an unchanged managed-file pack

The `luna uninstall <pack-id>` command SHALL remove every managed target and the requested-root record when every target content digest matches the digest recorded at installation. It SHALL not remove any managed content that differs from its recorded digest. It SHALL remove or retain transitive pack state according to whether those packs remain reachable from another requested root.

#### Scenario: Uninstall an unmodified single-file pack

- **WHEN** a user uninstalls `dotnet-gitignore` after its installed `.gitignore` remains unchanged
- **THEN** LunaPack removes `.gitignore`, its requested-root record, and its resolved lock record

#### Scenario: Uninstall an unmodified composite profile

- **WHEN** a user uninstalls `dotnet-project` after both component-managed files remain unchanged and no other requested root references its components
- **THEN** LunaPack removes both managed files and the composite and component pack records

#### Scenario: Preserve a modified managed file

- **WHEN** a user modifies a file installed by a bundled pack and runs `luna uninstall <pack-id>`
- **THEN** LunaPack preserves the modified file and project state and returns a non-success result

#### Scenario: Reject removal of an uninstalled pack

- **WHEN** a user runs `luna uninstall <pack-id>` without a corresponding requested-root record
- **THEN** LunaPack does not change project files or project state and returns a non-success result

### Requirement: Install a directly requested pack at a destination

LunaPack SHALL accept `luna install <pack-id> --destination <relative-directory>`
and apply the directory to every managed-file target owned directly by the
requested pack. It SHALL retain a pack manifest's declared targets when the
option is omitted. The destination SHALL be a non-empty path relative to the
project directory and SHALL not resolve outside it.

Dependencies resolved for the requested pack SHALL retain their declared
targets; the destination SHALL not relocate their managed files.

#### Scenario: Install a documentation pack into a selected directory

- **WHEN** a consumer installs a single-file documentation pack with
  `--destination docs/guidance`
- **THEN** LunaPack writes that file beneath `docs/guidance` and records its
  effective project-relative target

#### Scenario: Reject an unsafe destination

- **WHEN** a consumer supplies an absolute destination or one that resolves
  outside the project directory
- **THEN** LunaPack returns a non-success result and leaves project files and
  manifest state unchanged

#### Scenario: Preserve dependency targets

- **WHEN** a consumer installs a composite pack with a destination
- **THEN** any dependency-managed file uses its declared target rather than the
  composite pack's destination

### Requirement: Remap managed-file targets during installation

LunaPack SHALL resolve a managed file from its manifest-declared target to an effective project-relative target before preflight and mutation. `luna install` SHALL accept repeatable `--remap-directory <declared-directory>=<target-directory>` and `--remap-file <declared-file>=<target-file>` options. Command-line mappings SHALL take precedence over mappings on the requested pack in `lunapack.yml`, which SHALL take precedence over top-level mappings. Within each level, an exact file mapping SHALL take precedence over a directory mapping. A directory mapping SHALL retain the matched descendant suffix. `luna install --save-remap` SHALL save command-line mappings on the requested pack only after a successful installation and SHALL require at least one command-line mapping.

Whenever `luna install` or `luna update`, including either command's dry run, reports a remapped target, the output SHALL identify the declared target, effective target, owning pack, and definition source. The source SHALL distinguish command-line input, the matching pack entry in `lunapack.yml`, the top-level remap in `lunapack.yml`, and a retained target in `lunapack-lock.yml`.

Every declared and effective target supplied by remapping SHALL be non-empty, project-relative, and contained within the project directory. LunaPack SHALL reject invalid mappings, duplicate mappings of the same scope and source, and target ownership or filesystem conflicts before changing project files, configuration, or lock state. `--destination` SHALL not be combined with either remapping option.

#### Scenario: Remap a manifest target directory at installation

- **WHEN** a consumer runs `luna install docs-madr-template --remap-directory docs/adr=docs/internal/01-architecture/decisions`
- **THEN** LunaPack writes `docs/internal/01-architecture/decisions/template.md` and records that effective target as managed by `docs-madr-template`

#### Scenario: Rename a single managed file at installation

- **WHEN** a consumer runs `luna install docs-madr-template --remap-file docs/adr/template.md=docs/adr/_template.md`
- **THEN** LunaPack writes and records `docs/adr/_template.md` as the managed target for the declared `docs/adr/template.md` file

#### Scenario: Retain descendants under a mapped directory

- **WHEN** a directory mapping redirects `docs/adr` and a pack manages `docs/adr/records/template.md`
- **THEN** LunaPack retains `records/template.md` beneath the configured effective directory

#### Scenario: Reject ambiguous destination and remapping options

- **WHEN** a consumer supplies `--destination` together with a remapping option
- **THEN** LunaPack returns a non-success result without changing project files, configuration, or lock state

#### Scenario: Save installation remapping for later installs

- **WHEN** a consumer installs with a command-line mapping and `--save-remap`
- **THEN** LunaPack installs at the effective target and persists the mapping on that pack's `lunapack.yml` entry

#### Scenario: Report remapping definition source

- **WHEN** install, update, or a dry run reports a remapped managed target
- **THEN** the output identifies whether its effective target came from the command line, matching pack configuration, top-level project configuration, or lock file

#### Scenario: Preserve mappings after failed installation

- **WHEN** an installation with `--save-remap` fails before state persistence
- **THEN** LunaPack leaves the previous project mappings unchanged

### Requirement: Ignore managed targets through remapping

LunaPack SHALL treat the exact, case-sensitive remapping target `@ignore` as a
reserved exclusion for pack and link files. A file mapping SHALL exclude its
declared file. A directory mapping SHALL exclude every concrete declared target
beneath that directory while retaining existing file-over-directory
precedence. Install and update plans SHALL omit ignored files from filesystem
mutation and managed-file lock records. When an existing managed target becomes
ignored, update SHALL leave its local content unchanged and remove its lock
ownership. When an ignore mapping is removed, a later update SHALL be allowed
to install and manage a previously absent target.

#### Scenario: Ignore a managed directory during install

- **WHEN** a consumer installs with `--remap-directory docs/generated=@ignore`
- **THEN** LunaPack writes no files declared below `docs/generated` and records
  no lock ownership for them

#### Scenario: Retain a file exception below an ignored directory

- **WHEN** a directory maps to `@ignore` and an exact descendant file maps to a
  project-relative target
- **THEN** LunaPack ignores the other descendants and installs the exact file at
  its mapped target

#### Scenario: Stop managing an ignored installed file

- **WHEN** an installed managed file becomes matched by `@ignore` before update
- **THEN** LunaPack does not update or delete its local content and omits it from
  the new lock

#### Scenario: Install a target after removing ignore

- **WHEN** an ignored target has no local file and the consumer removes its
  ignore mapping before update
- **THEN** LunaPack writes the selected release content and records managed
  ownership

### Requirement: Preserve effective ownership during lifecycle operations

LunaPack SHALL use the effective managed-file targets recorded in `lunapack-lock.yml` for updates and uninstalls. An update SHALL apply retained managed files at their recorded effective targets and SHALL apply pack or top-level project remapping only to newly introduced declared targets. Changing configuration remapping after installation SHALL not relocate an already managed file; consumers SHALL use `luna mv` to relocate it explicitly.

#### Scenario: Update a remapped managed file

- **WHEN** an installed pack has a remapped managed target and a later selected release changes that managed file
- **THEN** `luna update` applies its strategy at the recorded remapped target

#### Scenario: Uninstall a remapped managed file

- **WHEN** an installed remapped managed file still matches its recorded digest and the consumer runs `luna uninstall` for its pack
- **THEN** LunaPack removes the file from its recorded remapped target

#### Scenario: Do not relocate an existing managed file after configuration change

- **WHEN** a consumer changes a pack or top-level remap after the matching managed file is already installed and then updates its pack
- **THEN** LunaPack retains the existing recorded target instead of moving it

### Requirement: Move managed files while retaining pack ownership

LunaPack SHALL provide `luna mv <source> <target>` to relocate one lock-recorded managed file or every managed file below a source directory. Both paths SHALL be non-empty project-relative paths contained within the project directory. A directory move SHALL preserve each managed file's descendant path and SHALL reject overlapping source and target directories. The command SHALL reject a source that identifies neither one uniquely owned lock target nor a directory containing managed files, a target already owned by another managed file, duplicate resulting targets, or a state where both source and target forms of any selected file exist. LunaPack SHALL validate the complete batch before mutation. When selected source files exist and targets do not, LunaPack SHALL move every file and update all lock records atomically. When selected source files do not exist but targets exist, LunaPack SHALL update only the matching lock records to adopt the target paths, retaining recorded digests for later lifecycle protection. `--save-remap` SHALL persist a reusable file or directory mapping derived from lock-recorded manifest-declared targets after the move succeeds.

#### Scenario: Move an installed ADR template

- **WHEN** `docs/adr/template.md` is a uniquely owned managed file and a user runs `luna mv docs/adr/template.md docs/architecture/adr/_template.md`
- **THEN** LunaPack moves the file to the target and records the target as the managed file location

#### Scenario: Rebind ownership to an already moved file

- **WHEN** a lock-recorded source is absent, its requested target exists, and a user runs `luna mv` with those paths
- **THEN** LunaPack leaves project files unchanged and updates the managed-file lock record to the target path

#### Scenario: Move a managed directory

- **WHEN** multiple managed files exist below `docs/adr` and a user runs `luna mv docs/adr docs/architecture/adr`
- **THEN** LunaPack moves every managed descendant, preserves relative paths, and updates all matching lock records in one transaction

#### Scenario: Save a managed directory move

- **WHEN** a consumer moves a managed directory with `--save-remap`
- **THEN** LunaPack persists one directory mapping from the common manifest-declared directory to the requested target for future installs

#### Scenario: Refuse an ambiguous move

- **WHEN** both the lock-recorded source and requested target files exist
- **THEN** LunaPack returns a non-success result without moving files or changing lock state

### Requirement: Adopt matching existing pack targets explicitly

LunaPack SHALL accept `--adopt-existing` during installation. It SHALL adopt an
existing unowned target only when every target to adopt has the exact SHA-256
digest of the source content that the pack would install. Without this option,
LunaPack SHALL retain its existing refusal to claim unowned targets.

If any proposed target differs from the source digest, LunaPack SHALL not copy,
delete, or claim any target and SHALL leave `lunapack.yml` and `lunapack-lock.yml`
unchanged.

#### Scenario: Adopt unchanged documentation

- **WHEN** a consumer installs a documentation pack with `--adopt-existing`
  and the existing target has the pack-content digest
- **THEN** LunaPack records ownership without replacing the target content

#### Scenario: Reject adoption of modified documentation

- **WHEN** a consumer installs a documentation pack with `--adopt-existing`
  and an existing target differs from the pack-content digest
- **THEN** LunaPack returns a non-success result without changing files or
  installation state

### Requirement: Persist destination selection

LunaPack SHALL preserve a directly requested pack's optional destination in both
`lunapack.yml` and `lunapack-lock.yml`, together with its resolved effective target
paths. A later uninstall SHALL remove the recorded effective targets after its
existing digest-protection checks pass.

#### Scenario: Remove a destination-installed pack

- **WHEN** a consumer uninstalls a destination-installed pack whose managed
  file still matches its recorded digest
- **THEN** LunaPack removes that file from its effective destination and removes
  the pack's destination metadata from both state files

### Requirement: Accept typed installation parameters

`luna install` SHALL accept repeatable `--parameter <name>=<value>` input and
the `-p` alias. LunaPack SHALL resolve each supplied value against the
declaration for that name, accepting boolean values only for `bool` parameters
and exact allowed values only for `enum` parameters. Repeating one name SHALL
be valid only for a multi-select enum and SHALL produce a unique array in input
order. An optional multi-select enum with no higher-precedence input SHALL
resolve to an empty array. LunaPack SHALL reject malformed entries, unknown
names, duplicate scalar names, duplicate multi-select values, and incompatible
values before changing project files or state.

Optional parameters with declared defaults SHALL bind those defaults when no
higher-precedence value exists. Required parameters with defaults SHALL remain
interactive inputs and offer the default when prompting so accepting the prompt
uses that default. A required multi-select enum SHALL require an explicit,
variable, composite-binding, default, or prompted value source; an array source
MAY be empty.

When the terminal is not interactive, LunaPack SHALL NOT prompt for parameters.
A required parameter with a declared default SHALL then resolve to that
default. A required parameter without a default and without a
higher-precedence value SHALL return a non-success result that names each such
parameter and the `--parameter` option, before changing project files or
state.

`luna install` and `luna update` SHALL accept `--prompt-parameters`. When set,
LunaPack SHALL prompt for every consumer-configurable graph parameter not
already supplied explicitly, including optional parameters, and SHALL offer
declared defaults. Hidden composite bindings SHALL remain fixed and unprompted.
LunaPack SHALL prompt parameters in their manifest declaration order. It SHALL
prompt a pack's parameters before evaluating that pack's outgoing reference
conditions, then traverse selected references in declaration order. A parameter
with `requiredWhen` SHALL be required exactly when its shared parameter
condition evaluates true. Parameters reachable only through inactive references
SHALL not be prompted. A pack reachable through any other active path SHALL
remain eligible for prompting.

#### Scenario: Supply a required string parameter

- **WHEN** a user runs `luna install repository-license-mit -p companyName=Lunaris`
- **THEN** LunaPack resolves `companyName` as the string `Lunaris` for that
  installation

#### Scenario: Supply multiple enum selections

- **WHEN** a user supplies `-p features=api -p features=docker` for a
  multi-select enum
- **THEN** LunaPack resolves `features` as the array `["api", "docker"]`

#### Scenario: Resolve an omitted optional multi-select enum

- **WHEN** an optional multi-select enum has no explicit input, variable,
  composite binding, or default
- **THEN** LunaPack resolves it as an empty array

#### Scenario: Prompt for optional configuration

- **WHEN** a user runs install or update with `--prompt-parameters`
- **THEN** LunaPack prompts for optional consumer-configurable parameters and offers each declared default

#### Scenario: Reject an invalid enum value

- **WHEN** a user supplies a value not declared by an enum parameter
- **THEN** LunaPack returns a non-success result without copying files or changing
  installation state

#### Scenario: Reject duplicate multi-select input

- **WHEN** a user supplies the same allowed value more than once for one
  multi-select enum
- **THEN** LunaPack returns a non-success result without copying files or
  changing installation state

#### Scenario: Accept a prompted parameter default

- **WHEN** a required parameter declares a valid default and the consumer
  submits an empty prompt response
- **THEN** LunaPack resolves the declared default for that installation

#### Scenario: Use a required parameter default without a terminal

- **WHEN** a required parameter declares a valid default, no higher-precedence
  value exists, and the terminal is not interactive
- **THEN** LunaPack resolves the declared default without prompting

#### Scenario: Reject an unresolved required parameter without a terminal

- **WHEN** a required parameter has no default and no higher-precedence value,
  and the terminal is not interactive
- **THEN** LunaPack returns a non-success result that names the parameter and
  the `--parameter` option without changing project files or state

#### Scenario: Prompt a conditionally required parameter

- **WHEN** a parameter's `requiredWhen` expression evaluates true from earlier
  prompted values, including membership or `isDefault` predicates
- **THEN** LunaPack prompts for that parameter in declaration order

#### Scenario: Skip parameters on an inactive branch

- **WHEN** a prompted answer makes one composite reference false
- **THEN** LunaPack does not prompt parameters reachable only through that
  reference

#### Scenario: Retain a shared pack reached by another branch

- **WHEN** one reference to a pack is false but another active reference reaches
  the same pack
- **THEN** LunaPack prompts that pack's unresolved consumer parameters once

### Requirement: Resolve project variables for pack parameters

Before validating required parameters, LunaPack SHALL bind a project variable
with the same name as a declared graph parameter unless `--no-variables` is
present or that name is supplied by repeatable `--skip-variable <name>`.
Explicit `--parameter` values SHALL take precedence over eligible project
variables. A project string array SHALL bind only to a multi-select enum and
SHALL preserve array order. Variables that cannot be converted to the declared
parameter type, contain duplicate selections, or contain a value outside the
enum's allowed set SHALL fail installation before mutation.

#### Scenario: Bind a matching project variable

- **WHEN** `lunapack.yml` defines `companyName` and the installed pack declares
  a required `companyName` string parameter without an explicit value
- **THEN** LunaPack uses the project variable to satisfy the parameter

#### Scenario: Bind a multi-select project variable

- **WHEN** `lunapack.yml` defines `features` as `[api, docker]` and the installed
  pack declares a compatible multi-select enum
- **THEN** LunaPack resolves `features` as `["api", "docker"]`

#### Scenario: Reject an invalid multi-select project variable

- **WHEN** a project variable array contains a duplicate or a value outside the
  multi-select enum declaration
- **THEN** LunaPack returns a non-success result without mutation

#### Scenario: Skip a matching project variable

- **WHEN** a user passes `--skip-variable companyName` and provides no other
  value for a required `companyName` parameter
- **THEN** LunaPack returns a non-success result for the missing required
  parameter without mutation

### Requirement: Resolve a composite graph's compatible parameter set

LunaPack SHALL collect parameter declarations from every pack in a resolved
installation graph before it validates inputs or plans managed files. For a
same-name declaration, the declaration nearest an installed root SHALL control
requiredness and enum values; all declarations SHALL retain the same type and
scalar-or-multi-select shape.
Composite reference bindings SHALL supply transient parameters when that name
is not declared by an installed root, and those values SHALL not be exposed to
or overridden by consumer input. Every remaining required graph parameter SHALL
have a resolved value source from explicit input, an eligible project variable,
a composite binding, a default, or a prompt before installation begins.

#### Scenario: Override a transient parameter declaration from the root

- **WHEN** a root and transient pack declare the same parameter with compatible
  types and scalar-or-multi-select shape but different requiredness or enum values
- **THEN** LunaPack uses the root declaration without merging enum values

#### Scenario: Bind a hidden transient parameter from a composite reference

- **WHEN** a composite reference supplies an allowed array for a multi-select
  enum declared only by its transient pack
- **THEN** LunaPack uses that array without exposing it to consumer input

#### Scenario: Reject a type-changing composite parameter override

- **WHEN** same-name declarations in a resolved graph use different types or
  differ between scalar and multi-select enum shape
- **THEN** LunaPack returns a non-success result before copying files or changing
  project state

### Requirement: Preserve rendered-file ownership semantics

LunaPack SHALL compute adoption comparisons and lock-file SHA-256 digests from
the rendered content of every condition-selected managed file. Files excluded
by a false condition SHALL not be copied or recorded. Existing preflight,
conflict detection, transaction rollback, and uninstall protections SHALL
apply to the rendered selected-file set.

#### Scenario: Adopt a rendered matching target

- **WHEN** `--adopt-existing` is used and an existing target matches its
  rendered template output
- **THEN** LunaPack records the target as managed without replacing its content

#### Scenario: Reject a rendered content mismatch

- **WHEN** an existing target differs from its rendered template output
- **THEN** LunaPack does not claim, replace, or record that target

### Requirement: Render lifecycle script arguments

LunaPack SHALL render each lifecycle script argument as a strict Scriban
template using the resolved graph parameters before dry-run formatting, trust
authorization, confirmation, or execution. Multi-select enum parameters SHALL
be exposed as arrays supporting the same membership behavior as managed-file
templates. Each rendered list item SHALL remain one process argument. `command`,
`runner`, and packed `file` values SHALL remain literal. An invalid argument
template or unknown variable SHALL fail planning before scripts execute or
project files or state change.

#### Scenario: Pass a parameter to a lifecycle script

- **WHEN** a script argument references a resolved pack parameter
- **THEN** dry-run, consent, and execution use the rendered value as one argument

#### Scenario: Test multi-select membership in a script argument

- **WHEN** a script argument template tests whether `features` contains
  `docker` and that value is selected
- **THEN** the rendered argument uses the matching branch

#### Scenario: Reject an unknown script parameter

- **WHEN** a script argument references an unknown parameter
- **THEN** LunaPack returns a non-success result before authorization or mutation

### Requirement: Authorize every lifecycle script before mutation

Before an install, update, or uninstall mutates managed files or project state, LunaPack SHALL build its complete applicable script plan for directly requested and transient packs. It SHALL evaluate script denial from portable project trust, global-user trust, and project-local user trust before applying `--scripts <prompt|run|skip>` or any persisted source or pack grant. If any applicable scope has `deny.scripts: true`, LunaPack SHALL deny every non-suppressed script without prompting or resolving an executable, regardless of the supplied `--scripts` value. It SHALL retain instructions, continue the lifecycle without denied scripts, and emit a warning for every denied hook before processing any hook or mutation. Each warning SHALL identify the pack, hook, and every project, global-user, or project-local user scope causing denial.

When no denial applies, LunaPack SHALL apply `--scripts <prompt|run|skip>`. The option SHALL default to `prompt`. `run` SHALL authorize every non-suppressed hook for that invocation without confirmation. `skip` SHALL execute no hooks and request no script confirmation. `prompt` SHALL authorize a hook only when its exact source identity is trusted, its source-identity-plus-pack-ID pair is trusted, or the user explicitly confirms it. Pack trust SHALL apply to every version of that ID from that exact source and SHALL not trust dependencies. Source trust SHALL apply only to packs resolved from that exact source identity.

For each script requiring consent, LunaPack SHALL show a structured confirmation containing the pack ID, hook type, optional description, and exact command and arguments that will run. LunaPack SHALL fail closed without executing scripts or mutating the operation when consent is declined, input is unavailable, or authorization cannot be established. `--dry-run` SHALL execute no scripts or emit execution-denial warnings and SHALL report each planned hook with `policy-denied` plus every denying scope when denial applies, or its selected consent mode otherwise.

#### Scenario: Denial overrides invocation approval

- **WHEN** any applicable trust scope denies scripts and a user runs install, update, or uninstall with `--scripts run`
- **THEN** LunaPack requests no confirmation, executes no script, warns with the denying scope, and continues the lifecycle

#### Scenario: Denial overrides persisted grants

- **WHEN** a source or pack grant would authorize a lifecycle script but an applicable scope denies scripts
- **THEN** LunaPack retains the grant, denies the script without prompting, warns with every denying scope, and continues the lifecycle

#### Scenario: Preserve instructions when scripts are denied

- **WHEN** an ordered lifecycle plan contains a policy-denied script and an instruction that is not otherwise suppressed
- **THEN** LunaPack skips the script and processes the instruction in its declared lifecycle order

#### Scenario: Warn before mutation for each denied hook

- **WHEN** applicable pre- and post-lifecycle scripts are denied by policy
- **THEN** LunaPack emits one warning per denied hook identifying its pack, hook, and denying scopes before processing any hook or managed-file mutation

#### Scenario: Confirm an untrusted script

- **WHEN** no script denial applies and an interactive install resolves an untrusted `preInstall` script
- **THEN** LunaPack shows its pack ID, hook, optional description, and exact command and executes it only after confirmation

#### Scenario: Decline before project mutation

- **WHEN** no script denial applies and a user declines any script in a pack's lifecycle plan
- **THEN** LunaPack executes no script and makes no managed-file or state change for that operation

#### Scenario: Deny an untrusted script without interactive input

- **WHEN** no script denial applies and an install, update, or uninstall cannot prompt for an applicable script that is not otherwise trusted
- **THEN** LunaPack returns a non-success result without executing the script or mutating that operation

#### Scenario: Run all scripts for one invocation

- **WHEN** no script denial applies and a user runs install, update, or uninstall with `--scripts run`
- **THEN** every non-suppressed script in that command is authorized without a confirmation prompt

#### Scenario: Skip all scripts for one invocation

- **WHEN** no script denial applies and a user runs install, update, or uninstall with `--scripts skip`
- **THEN** LunaPack applies the pack lifecycle without executing or prompting for any script

#### Scenario: Trust one pack without trusting its dependency

- **WHEN** no script denial applies and a trusted root pack resolves an untrusted dependency that declares a lifecycle script
- **THEN** LunaPack still requires authorization for the dependency script

#### Scenario: Trust a resolved source

- **WHEN** no script denial applies and a pack script comes from an exact configured-source identity present in effective trust
- **THEN** LunaPack authorizes that script without prompting

#### Scenario: Do not trust a rebound source name

- **WHEN** no script denial applies and a trusted source name is changed to identify another location
- **THEN** LunaPack requires authorization because the configured-source identity no longer matches

#### Scenario: Preview lifecycle scripts

- **WHEN** a user runs an install, update, or uninstall dry run
- **THEN** LunaPack lists applicable hooks with policy-denial origins or consent modes without executing any script, prompting for consent, or emitting execution-denial warnings

### Requirement: Execute lifecycle scripts without an implicit shell

LunaPack SHALL start each authorized command as the declared executable with its declared arguments, and each authorized packed file as the declared runner with the confined file path followed by its declared arguments. It SHALL not pass either form through a command shell or interpret shell operators, substitutions, redirects, or environment expansion. It SHALL preserve each argument as one process argument. Before authorization, LunaPack SHALL materialize resolved pack content into an operation snapshot and bind packed files to that snapshot. A packed file SHALL resolve within its snapshot root after canonicalization; missing files, rooted paths, and traversal outside the root SHALL fail before execution. No-follow traversal of links and reparse points is not part of this contract while ADR-0040 remains active.

#### Scenario: Pass metacharacters literally

- **WHEN** a hook argument contains characters that a command shell would interpret
- **THEN** LunaPack passes them as literal content in one process argument

#### Scenario: Invoke a file shipped in the pack

- **WHEN** a hook declares a script file beneath the resolved pack root and an explicit runner
- **THEN** LunaPack starts the runner with the canonical snapshotted file path as one argument

#### Scenario: Reject a packed script path escape

- **WHEN** a hook identifies a pack-relative script file that resolves outside the pack root through traversal
- **THEN** LunaPack returns a non-success result before executing any script or mutating the pack

#### Scenario: Execute the content that was authorized

- **WHEN** source content changes after LunaPack builds and displays the script plan
- **THEN** LunaPack executes the previously materialized snapshot rather than the changed source file

#### Scenario: Report process-start failure

- **WHEN** the declared executable cannot be started
- **THEN** LunaPack reports the hook and pack ID and returns a non-success result

### Requirement: Complete canceled lifecycle hooks without waiting for detached output handles

When cancellation stops a lifecycle hook, LunaPack SHALL cancel and close
redirected output readers after stopping the process tree. Output already
captured SHALL remain eligible for normal CLI rendering. LunaPack SHALL NOT wait
for detached descendants that retain inherited redirected output handles.

#### Scenario: Cancel while a detached descendant retains output

- **WHEN** a lifecycle hook is canceled after a detached descendant inherits a
  redirected output handle
- **THEN** LunaPack stops the hook process tree, closes redirected readers,
  records the canceled outcome, and completes without waiting for the
  descendant to exit

### Requirement: Apply transient lifecycle suppression

Every resolved transient pack SHALL participate in lifecycle planning and execute the same install or update hooks as a directly requested pack unless its incoming composite references suppress those lifecycle types. Suppression SHALL be expressed by lifecycle type, not script name. When the same transient pack is reachable through multiple references, LunaPack SHALL suppress the union of every incoming `disabledHooks` collection. Suppression on a transient reference SHALL not suppress hooks when that pack is also a directly requested root.

#### Scenario: Execute hooks for a transient installation

- **WHEN** installing a composite root introduces a transient pack with install hooks and no suppression
- **THEN** LunaPack authorizes and executes the transient pack's install hooks in graph order

#### Scenario: Suppress selected transient hooks

- **WHEN** a composite reference disables `preInstall` and `postInstall` for its referenced transient pack
- **THEN** LunaPack executes neither install hook for that transient pack

#### Scenario: Apply the most restrictive shared policy

- **WHEN** a shared transient pack has multiple incoming references with different disabled hooks
- **THEN** LunaPack suppresses every lifecycle type disabled by any incoming reference

#### Scenario: Preserve directly requested root hooks

- **WHEN** a pack is both directly requested and referenced transitively with disabled hooks
- **THEN** LunaPack does not apply transient-reference suppression to its directly requested root lifecycle

### Requirement: Run lifecycle hooks in deterministic phases

For a resolved graph, LunaPack SHALL run applicable hooks in stable dependency-first order. A newly installed pack SHALL use `preInstall` before managed-file mutation and `postInstall` after managed-file mutation. An already installed pack moving to a different resolved release SHALL use the incoming release's `preUpdate` and `postUpdate` hooks around its managed-file mutation. A newly introduced dependency during update SHALL use install hooks. Removed packs SHALL use the exact installed releases' `preUninstall` and `postUninstall` hooks around managed-file removal. Unchanged packs SHALL run no hooks.

LunaPack SHALL checkpoint configuration, lock state, and resulting managed-file digests after managed-file mutation and before applicable post hooks. A pre-hook failure SHALL prevent managed-file and state mutation. A handled post-hook failure SHALL return a non-success result and restore LunaPack-managed files, configuration, and lock state to their pre-operation state. A hard interruption after checkpoint persistence SHALL leave state aligned with the applied managed-file mutation. LunaPack SHALL report that external side effects created by a script cannot be rolled back.

LunaPack SHALL retrieve uninstall hooks from the exact releases in the installed graph. When those releases cannot be materialized from their source, LunaPack SHALL warn, skip uninstall hooks, and continue managed-file and state removal. LunaPack SHALL NOT substitute another release's hooks.

#### Scenario: Install a composite graph in dependency order

- **WHEN** a root and its dependency both declare install hooks
- **THEN** LunaPack executes dependency `preInstall` before root `preInstall`, applies the planned graph mutation, then executes dependency `postInstall` before root `postInstall`

#### Scenario: Update with incoming hooks

- **WHEN** an installed pack updates to a release that declares update hooks
- **THEN** LunaPack executes that incoming release's `preUpdate`, applies its managed-file update, and then executes its `postUpdate`

#### Scenario: Install a new dependency during update

- **WHEN** an update introduces a dependency that was not previously installed
- **THEN** the new dependency runs its install hooks rather than update hooks

#### Scenario: Stop after a pre-hook failure

- **WHEN** a pre-install or pre-update process exits unsuccessfully
- **THEN** LunaPack stops the operation without changing managed files, configuration, or lock state

#### Scenario: Restore managed state after a post-hook failure

- **WHEN** a post-install or post-update process exits unsuccessfully
- **THEN** LunaPack restores managed files, configuration, and lock state, reports the failed hook, and warns that external script side effects may remain

#### Scenario: Run uninstall hooks around removal

- **WHEN** an installed pack declares uninstall hooks and its exact release remains available
- **THEN** LunaPack runs `preUninstall`, removes managed files and checkpoints state, then runs `postUninstall`

#### Scenario: Continue uninstall when source is unavailable

- **WHEN** the exact installed release cannot be retrieved from its source
- **THEN** LunaPack warns, runs no uninstall hooks, and still removes the pack's managed files and state

LunaPack SHALL preserve a private backup and exact-byte digest of `lunapack.yml` before the first hook. It SHALL not reload project configuration from disk during hook execution. Immediately after every hook process exits, LunaPack SHALL verify that `lunapack.yml` still exists and has the same exact bytes. If it differs or is missing, LunaPack SHALL log an error identifying the pack and hook, restore the original manifest bytes, abort before another hook runs, and roll back LunaPack-owned managed files, configuration, and lock state. A script that changes and restores the same bytes before exit is outside this detection guarantee.

#### Scenario: Abort after a hook changes project configuration

- **THEN** LunaPack restores the original bytes, logs an error, aborts immediately, and rolls back LunaPack-owned state

#### Scenario: Abort after a hook removes project configuration

- **WHEN** a lifecycle hook removes `lunapack.yml`
- **THEN** LunaPack restores the file and aborts before any later hook or state commit

LunaPack SHALL use each installed pack's locked configured-source identity when selecting update candidates for roots and transitive packs. An ordinary latest-version update SHALL not move a pack to another source. An explicit `luna update <pack-id>@<version>` MAY select that version from another configured source only when it is unavailable from the locked source. Before mutation or script authorization, LunaPack SHALL show the pack ID, old source identity, new source identity, and security consequence and require interactive source-switch confirmation. Declining or unavailable confirmation SHALL leave the graph unchanged. Trust for the old source or source-plus-pack pair SHALL not authorize scripts from the new source.

#### Scenario: Update from the locked source

- **WHEN** the locked source contains a newer eligible release

#### Scenario: Refuse implicit source movement

- **WHEN** another source contains a newer release but the locked source does not
- **THEN** an ordinary update leaves the pack current at its locked-source release

#### Scenario: Confirm an explicit source switch

- **WHEN** an explicit requested version is unavailable from the locked source and available from another configured source
- **THEN** LunaPack shows both exact identities and switches only after the user confirms

#### Scenario: Deny a non-interactive source switch

- **WHEN** an explicit update would switch sources and interactive confirmation is unavailable
- **THEN** LunaPack returns a non-success result without changing files or state

- **WHEN** a confirmed source switch selects a release with lifecycle hooks
- **THEN** LunaPack evaluates script trust against the new source identity

Completed non-dry-run lifecycle commands SHALL confirm their result and append
recommendations selected from persisted post-operation state. Guidance SHALL
use a concrete pack ID when the completed command supplies one.

- **WHEN** `luna install <pack-reference>` successfully installs a requested
  root pack

#### Scenario: Update installed packs

audit`and`luna outdated`

#### Scenario: Uninstall a pack while others remain

- **WHEN** `luna uninstall <pack-id>` succeeds and at least one requested root
  remains installed
- **THEN** Luna confirms the uninstalled pack ID and recommends `luna discover`
  and `luna install <pack>`

#### Scenario: Uninstall the last pack

- **WHEN** `luna uninstall <pack-id>` succeeds and no requested root remains
  installed
- **THEN** Luna confirms the uninstalled pack ID, reports that no packs are
  installed, and recommends `luna discover` and `luna search <keyword>`

### Requirement: Report incomplete pack transaction rollback

When `luna install` or `luna update` fails after managed-file mutation begins,
rollback SHALL attempt every tracked restore entry. The command SHALL remain
non-successful, preserve the original operation failure, and report every
restore failure with its project-relative path and reason. If any restore entry
fails, LunaPack SHALL state that the project may be partially changed.

#### Scenario: Continue after a restore entry fails

- **WHEN** an install or update rollback has multiple restore entries and one
  restore entry fails
- **THEN** LunaPack attempts every remaining restore entry and returns a
  non-success result

#### Scenario: Report an incomplete rollback

- **WHEN** two restore entries fail while an install or update is rolling back
- **THEN** LunaPack reports the original operation failure, the project-relative
  path and reason for both restore failures, and a statement that the project
  may be partially changed

#### Scenario: Preserve complete rollback behavior

- **WHEN** an install or update fails and every rollback restore entry succeeds
- **THEN** LunaPack restores the pre-operation managed files, retains the
  original non-success result, and does not report that the project may be
  partially changed

#### Scenario: Report rollback failure after a post-mutation hook failure

- **WHEN** a post-install or post-update hook fails and rollback cannot restore a
  managed target
- **THEN** LunaPack reports the hook failure and the unresolved target path and
  reason, continues remaining restore entries, and states that the project may
  be partially changed

### Requirement: Guide recovery from an unresolved installation

When installation cannot resolve a syntactically valid pack reference from
configured sources, Luna SHALL preserve its transactional non-success behavior
and append commands that help locate an available pack.

#### Scenario: Install an unknown pack

- **WHEN** a user runs `luna install unknown-pack` and no configured source
  provides that pack
- **THEN** Luna reports that `unknown-pack` was not found, recommends `luna
search unknown-pack` followed by `luna discover`, and leaves project files and
  state unchanged

### Requirement: Install links through the managed-file lifecycle

`luna install <name>` SHALL resolve a configured link when the name identifies a
link and no requested root pack with that ID is installed. Before mutation,
LunaPack SHALL resolve the source, effective Git ref when applicable, selectors,
safe targets, and content digests, then preflight the complete plan. It SHALL
copy selected files and persist link ownership and provenance atomically. Link
files SHALL use existing conflict and explicit adoption rules. LunaPack SHALL
reject duplicate link installation.

#### Scenario: Install a configured local link

- **WHEN** a user installs a valid local-source link whose targets pass preflight
- **THEN** LunaPack copies every selected file and records the link and per-file ownership atomically

#### Scenario: Install a configured Git link

- **WHEN** a user installs a valid Git-source link
- **THEN** LunaPack copies files from one resolved commit and records that commit with per-file ownership

#### Scenario: Refuse a conflicting link installation

- **WHEN** a selected target contains unowned content or belongs to another root and no supported explicit adoption applies
- **THEN** LunaPack returns a non-success result without changing files, configuration, or lock state

### Requirement: Process ordered typed lifecycle hooks

LunaPack SHALL include every applicable typed hook from directly requested and transient packs in the lifecycle plan. It SHALL authorize all `script` hooks before processing any hook, preserve existing script trust and execution requirements, process pack events in the existing stable dependency-first lifecycle order, and process each event's hooks in manifest order. Composite-reference `disabledHooks` SHALL suppress every script and instruction hook for each named event. Incoming update releases and dependencies newly introduced by an update SHALL retain the existing event-selection rules.

#### Scenario: Process mixed hooks in declared order

- **WHEN** one `preInstall` event declares an instruction, a script, and another instruction in that order
- **THEN** LunaPack displays, executes, and displays those hooks in the declared order after all applicable scripts have been authorized

#### Scenario: Suppress every typed hook for an event

- **WHEN** a composite reference disables `postInstall` for a transient pack whose event contains script and instruction hooks
- **THEN** LunaPack processes none of that pack's `postInstall` hooks

#### Scenario: Preserve script trust enforcement

- **WHEN** an ordered hook list contains an untrusted script and an instruction
- **THEN** LunaPack requires script authorization before displaying the instruction or changing project files or state

### Requirement: Allow consumers to skip instruction hooks

`luna install` and every form of `luna update` SHALL accept `--skip-instructions`. When present, LunaPack SHALL not load, render, parse, display, or prompt for any instruction hook in that invocation. The option SHALL not suppress script hooks or change `--scripts <prompt|run|skip>` behavior. Without `--skip-instructions`, applicable instruction hooks SHALL be processed.

#### Scenario: Skip instructions without skipping scripts

- **WHEN** a user runs install or update with `--skip-instructions` for a pack containing script and instruction hooks
- **THEN** LunaPack processes script hooks under the selected script-consent mode and processes no instruction hooks

#### Scenario: Display instructions by default

- **WHEN** a user runs install or update without `--skip-instructions`
- **THEN** LunaPack processes every applicable non-suppressed instruction hook

### Requirement: Validate and summarize instruction hooks during dry run

With `--dry-run`, LunaPack SHALL load, render, and parse applicable instruction hooks so invalid content fails planning. It SHALL list each planned instruction hook with its pack ID, lifecycle event, file, templating state, and detected step count, but SHALL not enter guided step display or request instruction confirmation.

#### Scenario: Preview a valid instruction hook

- **WHEN** a user runs install or update with `--dry-run` and an applicable instruction hook is valid
- **THEN** LunaPack reports the hook and detected step count without displaying its guided flow or prompting

#### Scenario: Reject an invalid instruction during dry run

- **WHEN** a dry run encounters a missing instruction file or invalid enabled template
- **THEN** LunaPack returns a non-success result without executing hooks or changing project files or state

### Requirement: Verify locked managed files in strict audit

`luna audit --strict` SHALL compare each pack- and link-managed target recorded
in `lunapack-lock.yml` with its SHA-256 digest. It SHALL identify every missing
or mismatched target by owner and path without mutating project files or state.
By default it SHALL scan all targets; with `--fail-fast`, it SHALL stop after
the first missing or mismatched target. Other audit statuses SHALL remain
informational.

#### Scenario: Aggregate pack and link violations

- **WHEN** strict audit finds missing or mismatched targets in multiple pack or
  link records
- **THEN** it reports each affected owner and path and continues scanning the
  remaining targets

#### Scenario: Stop after the first integrity violation

- **WHEN** strict audit runs with `--fail-fast` and finds a missing or
  mismatched target
- **THEN** it reports that violation and stops scanning subsequent targets

#### Scenario: Preserve the default report-only audit

- **WHEN** a user runs `luna audit` without `--strict`
- **THEN** LunaPack preserves its existing report-only behavior and exit status

#### Scenario: Require strict mode for fail-fast

- **WHEN** a user runs `luna audit --fail-fast` without `--strict`
- **THEN** LunaPack reports invalid usage and returns exit code `1`

### Requirement: Confine strict audit reads

Strict audit SHALL normalize every lock target beneath the selected workspace
and SHALL reject existing symbolic-link or reparse-point ancestors and targets
as operation errors. It SHALL NOT hash content reached outside the workspace.

#### Scenario: Reject a target outside the workspace

- **WHEN** strict audit encounters a drive-relative or otherwise escaping
  target, or a target that crosses an existing filesystem alias
- **THEN** it reports an operation error without hashing outside content and
  returns exit code `1`

### Requirement: Distinguish strict audit outcomes in every format

`luna audit --strict` SHALL return exit code `0` when all locked targets match and
no blocking policy finding applies, `2` when a target is missing or modified or a
blocking policy finding applies, and `1` for invalid usage, invalid policy, or
unreadable project or target state. It SHALL report unreadable state as an
operation error, not as an integrity violation. The `text` and `json` formats
SHALL use the same evaluation and return the same exit code for the same project
state and options.

#### Scenario: Return success for matching targets

- **WHEN** strict audit can read project state, every locked target matches its
  recorded digest, and no blocking policy finding applies
- **THEN** it returns exit code `0`

#### Scenario: Return the integrity-violation code

- **WHEN** strict audit completes with one or more missing or modified targets or
  blocking policy findings
- **THEN** it returns exit code `2`

#### Scenario: Return the operation-error code

- **WHEN** strict audit encounters invalid command usage or invalid policy, or
  cannot read project or target state, including explicit-null required
  collections
- **THEN** it reports the operation error and returns exit code `1`

#### Scenario: Return the same exit code for JSON output

- **WHEN** a user combines `--strict` with `--format json`
- **THEN** LunaPack writes the strict audit result as JSON and returns the exit
  code that text output returns for the same project state and options

### Requirement: Warn about inherited lifecycle script environment

Before an authorized script starts, LunaPack SHALL compare inherited environment variable names with a platform-aware built-in allow-list plus the union of configured additions from project, project-local user, and global-user scopes. It SHALL report names outside the effective list without reporting values, while preserving the inherited child environment during this warning-only rollout.

#### Scenario: Warn about variables outside the effective allow-list

- **WHEN** an authorized script inherits variables not present in the built-in allow-list or any configured scope
- **THEN** LunaPack warns with the variable names before launching the script and leaves the child environment unchanged

#### Scenario: Merge allowed-variable additions across scopes

- **WHEN** a variable name is configured in any one of the project, project-local user, or global-user scopes
- **THEN** LunaPack includes that name in the effective allow-list and does not report it as outside the list

#### Scenario: Do not reveal inherited variable values

- **WHEN** LunaPack warns about an inherited variable outside the effective allow-list
- **THEN** the warning contains its name but not its value

#### Scenario: Do not warn for scripts that will not execute

- **WHEN** a script is denied, skipped, excluded by its condition, or only shown in a dry run
- **THEN** LunaPack emits no environment warning for that script

### Requirement: Enforce lifecycle script timeouts

LunaPack SHALL apply a 300-second default wall-clock limit to each script hook. Configured values SHALL range from 1 through 1,800 seconds, and the smallest explicitly configured value across scopes SHALL take effect. On timeout, LunaPack SHALL terminate the full process tree, fail the hook, and report timeout distinctly from user cancellation.

#### Scenario: Apply the default script timeout

- **WHEN** no project, project-local user, or global-user scope configures a timeout
- **THEN** each executed script hook has a 300-second wall-clock limit

#### Scenario: Apply the strictest configured timeout

- **WHEN** multiple scopes configure valid timeouts
- **THEN** the smallest configured value limits every executed script hook

#### Scenario: Terminate a process tree on timeout

- **WHEN** a script hook exceeds its effective timeout while its process has descendants
- **THEN** LunaPack terminates the script and its descendants, reports a timeout failure, and applies existing lifecycle failure and rollback behavior

#### Scenario: Distinguish timeout from user cancellation

- **WHEN** the caller cancels script execution before the effective timeout expires
- **THEN** LunaPack terminates the full process tree and reports user cancellation rather than timeout

### Requirement: Record lifecycle script execution attempts

Luna SHALL record each lifecycle script process attempt, including attempts
that fail to start, are cancelled, or exit unsuccessfully. Each entry SHALL
identify the lifecycle event, resolved executable, pack ID and version, UTC
timestamp, sanitized arguments, duration in milliseconds, outcome, and numeric
exit code when available. Instruction hooks and scripts not executed because
they are skipped, denied, or conditionally ignored SHALL not be recorded.

#### Scenario: Record a successful invocation

- **WHEN** a lifecycle script executes successfully under `--scripts run`
- **THEN** history records the event, executable, pack and version, sanitized
  arguments, invocation-level `--scripts run` authorization source, duration,
  successful outcome, and exit code

#### Scenario: Record an unsuccessful invocation

- **WHEN** a script process fails to start, is cancelled, or exits
  unsuccessfully
- **THEN** history records the corresponding outcome and includes a numeric
  exit code when the process provides one

#### Scenario: Omit hooks that do not execute

- **WHEN** a script is skipped, denied, or conditionally ignored, or an
  instruction hook is displayed
- **THEN** Luna creates no history entry for that hook

### Requirement: Identify the script authorization source

Each recorded entry SHALL identify whether the script was authorized by
invocation-level `--scripts run`, persisted trust, or interactive confirmation.
For persisted trust, the entry SHALL identify every applicable project,
local-user, or global-user scope.

#### Scenario: Record persisted trust scopes

- **WHEN** persisted trust authorizes a lifecycle script from multiple scopes
- **THEN** the history entry identifies each applicable trust scope

#### Scenario: Record interactive confirmation

- **WHEN** a user explicitly confirms an otherwise untrusted lifecycle script
- **THEN** the history entry identifies interactive confirmation as its
  authorization source

### Requirement: Bound and protect per-user history

Luna SHALL store one per-user history at
`~/.lunapack/lifecycle-hook-history.jsonl`, retain at most 100 entries, and evict
the oldest entries first. The history file SHALL be accessible only to the
current user and SHALL not contain project paths or process environment values.

#### Scenario: Evict the oldest entry at capacity

- **WHEN** a new history entry is added while 100 entries are already retained
- **THEN** Luna retains the newest 100 entries and removes the oldest entry

#### Scenario: Exclude project paths and environment values

- **WHEN** Luna records a lifecycle script execution
- **THEN** the history entry contains neither the project path nor process
  environment values

### Requirement: Redact secret-like arguments before persistence

Before storing arguments, Luna SHALL replace values associated with
case-insensitive argument names containing `password`, `passwd`, `secret`,
`token`, `credential`, `authorization`, `auth`, `api[-_]?key`, or
`access[-_]?key` with `[REDACTED]`. Redaction SHALL cover separate-value and
`name=value` forms. Other arbitrary secret values may remain and SHALL be
documented as a limitation.

#### Scenario: Redact separate and assigned secret values

- **WHEN** a script argument contains `--token value` or `api_key=value`
- **THEN** the stored arguments replace each associated value with
  `[REDACTED]`

### Requirement: Preserve hook results when history writes fail

If Luna cannot persist a history entry, it SHALL warn without changing the
hook's success or failure result or the lifecycle operation's existing
rollback behavior.

#### Scenario: Preserve a successful hook result

- **WHEN** a script succeeds but writing its history entry fails
- **THEN** Luna warns about the history failure and preserves the successful
  hook result

#### Scenario: Preserve a failed hook result

- **WHEN** a script fails and writing its history entry also fails
- **THEN** Luna warns about the history failure and preserves the original
  script failure result

### Requirement: Inspect recent lifecycle history

`luna hooks history` SHALL display entries newest first, showing the newest 20
by default. `--limit <count>` SHALL accept integers from 1 through 100. The
command SHALL be read-only, SHALL not create or alter the history file, and
SHALL provide no clear operation. Users SHALL delete history by removing the
sidecar.

#### Scenario: Read history when no file exists

- **WHEN** a user runs `luna hooks history` before any entry has been recorded
- **THEN** Luna reports an empty history without creating the sidecar

#### Scenario: Limit displayed entries

- **WHEN** a user runs `luna hooks history --limit 5` with at least five entries
- **THEN** Luna displays the five newest entries in newest-first order without
  changing the file

#### Scenario: Report invalid or unreadable history

- **WHEN** the history file cannot be read or contains invalid data
- **THEN** the command returns a non-success result and does not report an
  empty successful history

#### Scenario: Delete history manually

- **WHEN** a user removes the history sidecar and runs `luna hooks history`
- **THEN** Luna reports an empty history without recreating the sidecar

### Requirement: Show complete lifecycle consent details

Before requesting script authorization, LunaPack SHALL display the pack ID,
resolved command and arguments, and optional script description, regardless of
the minimum log level.

#### Scenario: Keep consent details visible with restricted logging

- **WHEN** a lifecycle script requests consent while the minimum log level is
  warning or error
- **THEN** LunaPack displays the pack ID, resolved command and arguments, and
  optional description before confirmation

### Requirement: Render lifecycle commands and history safely

Luna SHALL render pack-controlled lifecycle command text, descriptions, and
persisted history fields without emitting terminal control characters. Control,
format, line-separator, paragraph-separator, and bidirectional override
characters SHALL appear as visible escape notation in CLI output. Safe rendering
SHALL not change the original argument vector delivered to a process.

#### Scenario: Escape terminal controls before consent

- **WHEN** a lifecycle command or description contains ANSI, line-control, or
  bidirectional control characters
- **THEN** the consent prompt displays visible escapes and does not emit the
  controls to the terminal

#### Scenario: Escape terminal controls from persisted history

- **WHEN** a valid history entry contains terminal control characters
- **THEN** `luna hooks history` displays visible escapes, and the history file
  remains unchanged

#### Scenario: Preserve executable arguments

- **WHEN** safe rendering escapes a lifecycle argument
- **THEN** the script process still receives the original literal argument

### Requirement: Screen managed text before lifecycle changes

`luna install` and `luna update` SHALL screen eligible final managed-file content planned for creation or replacement after template rendering and merge planning, before hooks execute or project files or state change. Findings SHALL identify the effective project-relative target.

#### Scenario: Report a rendered install finding

- **WHEN** an install renders a managed template containing a hidden character for effective target `docs/readme.md`
- **THEN** LunaPack reports the finding against `docs/readme.md` before applying the plan

#### Scenario: Screen merged update content

- **WHEN** an update plans a merge whose resulting text contains a hidden character
- **THEN** LunaPack reports the finding in the final planned target content

#### Scenario: Screen a dry-run plan

- **WHEN** an install or update dry run plans eligible text containing a hidden character
- **THEN** LunaPack reports the same finding without changing project files or state

#### Scenario: Block before lifecycle side effects

- **WHEN** enforcement is enabled and a lifecycle plan contains a high-confidence finding without an override
- **THEN** LunaPack stops before executing hooks or changing project files, configuration, or lock state

### Requirement: Screen installed managed text during audit

`luna audit` SHALL screen existing eligible managed-file targets and report findings with their installed project-relative paths. Findings SHALL not change audit exit status or mutate project files, configuration, or lock state.

#### Scenario: Report a finding in an installed file

- **WHEN** an existing installed managed-file target contains a hidden character
- **THEN** `luna audit` reports the finding against that target

#### Scenario: Preserve audit state

- **WHEN** `luna audit` reports hidden-character findings
- **THEN** it leaves all files and project state unchanged and does not fail solely because findings exist

### Requirement: Evaluate source policy during planning

Install, update, and link planning SHALL evaluate project source and Git-pin
policy for every source identity that the operation would consume. LunaPack
SHALL perform the check before contacting a denied source, prompting to add a
missing external source, authorizing scripts, or mutating project state.

#### Scenario: Reject a denied source before access

- **WHEN** blocking policy denies the normalized identity of a source required
  by an install plan
- **THEN** LunaPack reports the finding before remote source access or project
  mutation and does not continue that plan

#### Scenario: Warn and continue for an unpinned source

- **WHEN** report-only policy requires commit pins and a plan consumes a Git
  branch
- **THEN** LunaPack reports the finding and continues source planning

#### Scenario: Check a missing external source before consent

- **WHEN** a pack-defined external source would be added to the workspace and
  violates blocking policy
- **THEN** LunaPack does not prompt for source addition and leaves project state
  unchanged

#### Scenario: Check a planned link

- **WHEN** a configured link consumes a source or Git ref that violates policy
- **THEN** planning reports or blocks the finding before target mutation

### Requirement: Preserve report-only planning compatibility

Report enforcement SHALL emit policy warnings while preserving the operation's
existing result when no independent planning, trust, validation, or
transaction error occurs. A report-only dry run SHALL present the findings and
complete without changing project state.

#### Scenario: Complete a report-only plan

- **WHEN** a valid install or update plan has only report-only policy findings
- **THEN** LunaPack reports every unwaived finding and completes the plan under
  existing lifecycle rules

#### Scenario: Preview report-only findings

- **WHEN** a dry run produces report-only findings
- **THEN** the dry run reports them without executing hooks or changing project
  files, configuration, or lock state

### Requirement: Stop blocked plans before side effects

Blocking enforcement SHALL make an unwaived policy finding a non-success plan
result before script authorization, hook execution, managed-file mutation,
source addition, or project-state persistence. Trust, `--scripts run`, and
interactive approval SHALL NOT bypass the policy result.

#### Scenario: Block before source consent

- **WHEN** a missing external source has a blocking policy finding
- **THEN** LunaPack returns non-success without asking for source-addition
  consent or recording the source

#### Scenario: Block before script trust

- **WHEN** a plan has a blocking policy finding and also resolves a matching
  source or pack trust grant
- **THEN** LunaPack stops the plan without using the grant to continue

#### Scenario: Preserve prior state after blocking

- **WHEN** a blocking policy finding occurs during install or update planning
- **THEN** LunaPack leaves managed files, `lunapack.yml`, and
  `lunapack-lock.yml` unchanged

### Requirement: Apply script-mode policy to lifecycle commands

Install, update, and uninstall SHALL evaluate the selected lifecycle-script
mode against project policy. Report enforcement SHALL continue with the normal
authorization path; block enforcement SHALL stop the operation before script
trust or command resolution.

#### Scenario: Block run mode before authorization

- **WHEN** blocking policy excludes `run` and an install or update selects
  `--scripts run`
- **THEN** LunaPack rejects the command before consent, persisted trust, or
  executable resolution

#### Scenario: Permit skip mode for cleanup

- **WHEN** policy permits `skip` and a user uninstalls with `--scripts skip`
- **THEN** LunaPack applies the existing digest-protected uninstall flow without
  authorizing scripts

#### Scenario: Report a disallowed uninstall mode

- **WHEN** report-only policy excludes the selected uninstall script mode
- **THEN** LunaPack reports the mode finding and continues existing uninstall
  authorization

### Requirement: Evaluate policy against strict-audit lock evidence

`luna audit --strict` SHALL evaluate project policy using the configured
identities, Git refs, and external-source evidence recorded in
`lunapack.yml` and `lunapack-lock.yml`. This SHALL require no network access
and SHALL not mutate project state. A policy does not apply to managed content
that has no source-policy or Git-ref subject.

#### Scenario: Audit denied installed provenance

- **WHEN** blocking policy denies a normalized source identity recorded by an
  installed pack or link
- **THEN** strict audit reports the source-policy violation

#### Scenario: Audit external-source pinning

- **WHEN** policy requires Git commit pins and locked external-source evidence
  records a symbolic ref
- **THEN** strict audit reports the commit-pin violation without contacting the
  remote

#### Scenario: Preserve offline strict audit

- **WHEN** strict audit evaluates policy
- **THEN** it uses only loaded project and lock state and performs no network
  resolution

### Requirement: Map strict policy findings to audit outcomes

Strict audit SHALL report every unwaived policy finding. Blocking, unwaived
policy findings SHALL contribute to the existing integrity-violation outcome;
report-only or waived findings SHALL NOT fail an otherwise clean strict audit.
Malformed or unsupported policy SHALL remain an operation error.

#### Scenario: Return integrity failure for blocking policy

- **WHEN** strict audit completes with one or more unwaived policy findings
  under block enforcement and no operation error
- **THEN** it returns exit code `2`

#### Scenario: Preserve success for report-only policy

- **WHEN** strict audit has only report-only policy findings and every locked
  target matches
- **THEN** it reports the findings and returns exit code `0`

#### Scenario: Preserve success for waived blocking policy

- **WHEN** every blocking policy finding is covered by an active exact waiver
  and managed targets match
- **THEN** strict audit reports the waivers and returns exit code `0`

#### Scenario: Return operation error for invalid policy

- **WHEN** strict audit cannot load or validate project policy
- **THEN** it reports an operation error and returns exit code `1`

### Requirement: Keep fail-fast limited to managed-target scanning

`--fail-fast` SHALL retain its existing target-scan behavior. Strict audit
SHALL still evaluate and report the complete deterministic policy result; a
policy finding SHALL NOT silently make one lock target replace another during
integrity scanning.

#### Scenario: Report all policy findings with fail-fast

- **WHEN** strict audit uses `--fail-fast` and multiple policy findings exist
- **THEN** it reports all deterministic policy findings before applying the
  existing fail-fast managed-target scan

### Requirement: Reject invalid lifecycle options before processing references

`luna install`, `luna update`, and `luna uninstall` SHALL reject an unknown
option, and an option of the command in place of a required option value, before
they process the first reference. The rejected command SHALL return exit code `1`
and SHALL NOT change project files, project state, or user state.

#### Scenario: Reject an unknown option

- **WHEN** a user runs `luna uninstall <pack> --dry-run`, or passes any other
  option that the command does not define, before, between, or after references
- **THEN** LunaPack reports the unrecognized option and changes nothing

#### Scenario: Reject an option in place of a value

- **WHEN** an option that requires a value is followed by an option of the command,
  such as `luna install <pack> --destination --dry-run`
- **THEN** LunaPack names the option without a value and the option it found, and
  changes nothing
- **AND** it does the same for short aliases, bundled short options, and values
  attached with `=` or `:`, such as `-d -D`, `-d -Da`, `-d=-D`, and `-d:-D`

#### Scenario: Reject conflicting pack options before a link changes

- **WHEN** a user runs `luna install <link> <pack>` with options that packs
  cannot combine, such as `--no-variables --skip-variable <name>`
- **THEN** LunaPack changes neither the link nor the pack

### Requirement: Reject lifecycle option values that start with a dash

`luna install`, `luna update`, and `luna uninstall` SHALL reject a
`--destination`, `--parameter`, `--skip-variable`, or `--scripts` value that
starts with `-` or a typographic dash before they process the first reference.
`luna install` and `luna update` SHALL also reject such values for
`--remap-file` and `--remap-directory`. A remapping source that starts with a
dash remains available with a `./` prefix. The part of a parameter value after
`=` MAY start with a dash.

#### Scenario: Reject an unknown option as a remapping

- **WHEN** a user runs install or update with `--remap-file --bogus=x` or
  `--remap-directory --bogus=x`
- **THEN** LunaPack reports the missing value, returns exit code `1`, and changes nothing

#### Scenario: Accept an escaped remapping source

- **WHEN** a user remaps a source starting with a dash using `./`, such as
  `--remap-file ./--name.txt=renamed.txt`
- **THEN** LunaPack applies the mapping to the source named `--name.txt`

#### Scenario: Reject a destination that starts with a dash

- **WHEN** a user runs `luna install <pack> --destination --bogus`, or passes
  another destination that starts with `-` or a typographic dash
- **THEN** LunaPack changes nothing and explains that `./--bogus` selects a
  directory with that name

#### Scenario: Accept an escaped destination

- **WHEN** a user runs `luna install <pack> --destination ./--bogus`
- **THEN** LunaPack installs the pack into the directory `--bogus`

#### Scenario: Accept a dash inside a parameter value

- **WHEN** a user runs `luna install <pack> --parameter level=-1`
- **THEN** LunaPack passes `-1` as the value of the parameter `level`

### Requirement: Validate every lifecycle reference before processing any

`luna install`, `luna update`, and `luna uninstall` SHALL accept references of the
form `<id>` or `<id>@<version>` with pack-ID syntax and a semantic version. When
any reference has another form, the command SHALL return exit code `1` without
processing a reference. A reference with valid syntax that fails later SHALL NOT
revert the references processed before it.

#### Scenario: Reject an invalid reference among valid references

- **WHEN** one of several references has invalid syntax, such as `/D`,
  `pack@latest`, or an option written with a typographic dash
- **THEN** LunaPack reports that reference and processes none of the references

#### Scenario: Keep earlier results when a valid reference fails

- **WHEN** every reference has valid syntax and a later one names an unknown pack
- **THEN** LunaPack returns a non-success result and keeps the results of the
  references processed before it

### Requirement: Preview a pack uninstall

`luna uninstall` SHALL accept `--dry-run` (`-D`) for packs. The preview SHALL use
the removal plan of the real command. It SHALL report removed packs, the action
for each of their managed files, hook handling, and external sources that lose
their last consumer. It SHALL NOT ask for script consent, run a hook, or change
project files or state.

#### Scenario: Preview an uninstall

- **WHEN** a user runs `luna uninstall <pack> --dry-run` for an installed pack
- **THEN** LunaPack lists the packs and files that the command would remove and
  returns exit code `0` without changing the workspace

#### Scenario: Show files that stay

- **WHEN** a removed pack recorded a target that another installed pack still
  uses, or content merged by lines or as JSON
- **THEN** the preview says that the file stays in the project

#### Scenario: Preview an uninstall of a required pack

- **WHEN** another installed pack requires the requested pack
- **THEN** the preview says that the pack stays installed and that only its entry in
  `lunapack.yml` is removed

#### Scenario: Reject a modified target in the preview

- **WHEN** a file that the uninstall would remove was modified
- **THEN** the preview fails with the message and exit code of the real command

#### Scenario: Preview without the pack source

- **WHEN** the installed release cannot be loaded from its source
- **THEN** the preview warns that uninstall hooks are unavailable and still lists
  the packs and files that would be removed

#### Scenario: Preview several packs

- **WHEN** a text preview names several packs
- **THEN** LunaPack plans each of them against the current state

### Requirement: Check the resulting state in lifecycle previews

A pack install, update, or uninstall preview SHALL fail when the resulting project
state could not be saved, with the message of the real command. It SHALL NOT write
this state. An update that would save nothing SHALL NOT be checked.

#### Scenario: Preview a state that exceeds a limit

- **WHEN** the lock file that an install would write exceeds its resource limit
- **THEN** the text preview and the install fail with the same message and exit code
  `1`
- **AND** a JSON plan is `rejected` with the finding `plan.state.invalid`

#### Scenario: Preview a source-only update that exceeds a limit

- **WHEN** a named or all-packs update would only add an external source, and
  the resulting project configuration exceeds its resource limit
- **THEN** the preview and an update with source approval fail with the same
  message and exit code `1`
- **AND** a JSON plan is `rejected` with the finding `plan.state.invalid`

### Requirement: Limit JSON lifecycle output to one dry run

`luna install`, `luna update`, and `luna uninstall` SHALL reject
`--format json` without `--dry-run`, with more than one reference, or with an
option that requires prompts, before planning starts. `luna update` without a
reference SHALL produce one plan for all installed packs.

#### Scenario: Reject JSON for a real change

- **WHEN** a user runs `luna install <pack> --format json` without `--dry-run`
- **THEN** LunaPack changes nothing, writes a JSON object with `result: null`,
  and returns exit code `1`

#### Scenario: Reject several references

- **WHEN** a user requests a JSON plan for two packs
- **THEN** LunaPack rejects the command with `result: null` and exit code `1`

#### Scenario: Plan all updates

- **WHEN** a user runs `luna update --dry-run --format json`
- **THEN** LunaPack emits one plan that covers every installed pack

#### Scenario: Reject prompting options

- **WHEN** a user combines `--format json` with `--prompt` or
  `--prompt-parameters`
- **THEN** LunaPack rejects the command with `result: null` and exit code `1`

#### Scenario: Plan without prompting

- **WHEN** a JSON dry run runs in an interactive terminal and a parameter has a
  default
- **THEN** LunaPack uses the default without asking

#### Scenario: Require a missing parameter

- **WHEN** a JSON dry run needs a required parameter that has no value
- **THEN** the plan is rejected, and standard error names the `--parameter`
  option to pass

### Requirement: Promote an installed dependency to a requested pack

LunaPack SHALL add a compatible installed dependency to `lunapack.yml` as a
requested root at its locked release. LunaPack SHALL validate project policy,
the recorded source and release, and direct installability. Promotion SHALL
preserve the lock, managed targets and ownership, and local edits without
rendering files, approving external sources, or running hooks.

#### Scenario: Promote the locked release

- **WHEN** `luna install <pack-id>` names a directly installable dependency
  already in the lock
- **THEN** LunaPack adds the root using the locked destination and release
  even if a newer release is available
- **AND** it records a version pin only if an exact version was requested

#### Scenario: Preview a promotion

- **WHEN** the same request includes `--dry-run`
- **THEN** LunaPack reports the locked release and the proposed addition
  without writing files or state, prompting for parameters, or running hooks

#### Scenario: Reject an incompatible promotion

- **WHEN** the request specifies a different version or destination, or
  supplies parameter, variable, adoption, or remapping options
- **THEN** LunaPack rejects the request before mutation and identifies how
  to request the installed dependency as it is

#### Scenario: Reject a dependency whose recorded release cannot be installed directly

- **WHEN** policy blocks the promotion, the recorded source or release cannot
  be verified, or the release is not directly installable
- **THEN** LunaPack reports the reason and leaves the workspace unchanged

#### Scenario: Uninstall one of the roots after promotion

- **WHEN** either the promoted dependency or its original dependent root is
  uninstalled
- **THEN** LunaPack keeps the dependency and its files while another
  requested root still requires it

### Requirement: Update confirmation requires interactive input

For `luna update --prompt`, including text dry runs, LunaPack SHALL reject a
non-interactive terminal or redirected standard input with exit code 1 and a
clear diagnostic after option validation and before checking sources or update
availability, even when no updates are available. It SHALL not modify project
files or state.

#### Scenario: Prompt requested with redirected input

- **WHEN** a user runs `luna update --prompt` with redirected standard input
- **THEN** LunaPack reports that `--prompt` requires an interactive terminal,
  exits with code 1, and does not check for updates or change project state

### Requirement: Require source approval for updates

`luna update` SHALL require approval for every external source that the updated
graph needs and the workspace does not configure, under the same rules as
`luna install`. Without approval, the update SHALL change nothing. Results of packs
and links that the same command processed before it SHALL remain. An approved source
SHALL be added to the workspace configuration even when the selected files are the
same as before.

#### Scenario: Update to a version that adds a source without approval

- **WHEN** a pack or one of its dependencies requires a source that is not
  configured, interaction is unavailable, and the user runs `luna update` without
  `--accept-sources`
- **THEN** LunaPack returns a non-success result without fetching the source
  content or changing project files or state

#### Scenario: Update a pack whose version is unchanged

- **WHEN** an installed version now requires another source and the user runs
  `luna update` for that pack or for all packs
- **THEN** LunaPack requires approval before it fetches the source content

#### Scenario: Update again with an approved source

- **WHEN** a later version requires a source that an earlier install or update added
  to the workspace
- **THEN** LunaPack updates the pack without requesting approval

#### Scenario: Update to a version that changes a source

- **WHEN** a later version requires another repository, ref, or base path
- **THEN** LunaPack requires approval for the changed source

#### Scenario: Update to a replacement that adds a source

- **WHEN** a pack that replaces an installed pack requires a source that is not
  configured and the user updates by the earlier ID, by the new ID, or all packs
- **THEN** LunaPack requires approval and leaves the installed pack unchanged without it

#### Scenario: Update several packs when a later one needs approval

- **WHEN** a user names several packs and the update of a pack with a pinned version
  needs approval that is not given
- **THEN** LunaPack returns a non-success result, leaves that pack and the packs after
  it unchanged, and keeps the updates of the packs before it

### Requirement: Report required source approval without requesting it

`luna update --dry-run` and `luna outdated` SHALL report a source that needs
approval and SHALL NOT request or record approval. `luna outdated` SHALL resolve
only the ref of that source and SHALL NOT fetch its content.

#### Scenario: Preview an update that adds a source

- **WHEN** a user runs `luna update --dry-run` for a version that adds a source
- **THEN** LunaPack reports the source as requiring approval, as an install preview
  does, and a later update still requires approval

#### Scenario: Report an installed version that needs a new source

- **WHEN** an installed version requires a source that is not configured and the
  user runs `luna outdated`
- **THEN** LunaPack reports the pack with the reason
  `external source approval required`

### Requirement: Limit access to a source before approval

Before approval, an install or update that is not a dry run SHALL resolve only the
declared ref of an external source and SHALL NOT fetch its content. A dry run MAY
fetch the content to plan the file changes. It SHALL store that content only in a
temporary folder and SHALL remove the folder before the command ends. When blocking
project policy denies the source, LunaPack SHALL NOT contact it, also in a dry run.

#### Scenario: Decline a source in an update

- **WHEN** an update needs a new source and approval is not given
- **THEN** LunaPack has resolved the declared ref of the source and has not fetched
  its content

#### Scenario: Preview content of a source that is not approved

- **WHEN** a dry run of an install or update needs a new source
- **THEN** LunaPack fetches the content into a temporary folder, reports the planned
  file changes, and removes the folder

#### Scenario: Preview an update with a denied source

- **WHEN** blocking project policy denies the new source and the user runs
  `luna update --dry-run`
- **THEN** LunaPack reports the policy finding without contacting the source

### Requirement: Decline source confirmations by default

The confirmations for adding external sources and for switching a pack to another
configured source SHALL default to no. LunaPack SHALL show the default in the prompt
and SHALL decline when the user presses Enter or when the answer cannot be read.

#### Scenario: Press Enter at a source confirmation

- **WHEN** LunaPack asks to add external sources or to switch the source of a pack and
  the user presses Enter
- **THEN** LunaPack declines the request and changes neither configuration, managed
  files, nor lock state

#### Scenario: Read no answer at a source confirmation

- **WHEN** LunaPack asks for one of these confirmations and cannot read an answer
- **THEN** LunaPack declines the request
