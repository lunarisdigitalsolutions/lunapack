# cli-project-configuration Specification

## Purpose

Define the initial project configuration workflow for a consumer that starts using LunaPack with a local pack source.

## Requirements

### Requirement: Initialize a LunaPack project manifest

The `luna init` command SHALL create `lunapack.yml` and `lunapack-lock.yml` in the current directory when neither exists. Each generated document SHALL conform to its version-1 schema and contain only schema-required properties. The project configuration SHALL contain schema version `1` and empty required `sources` and `packs` collections. The lock file SHALL contain schema version `1` and an empty required `packs` collection. Optional empty or default-valued links, remapping, trust, variables, and denial properties SHALL be omitted.

#### Scenario: Initialize an unconfigured directory

- **WHEN** a user runs `luna init` in a directory without `lunapack.yml` or `lunapack-lock.yml`
- **THEN** LunaPack creates schema-valid project and lock files containing only their required version and empty pack or source properties

#### Scenario: Refuse to replace an existing manifest

- **WHEN** a user runs `luna init` in a directory that already contains `lunapack.yml` or `lunapack-lock.yml`
- **THEN** LunaPack leaves existing project state unchanged and returns a non-success result

### Requirement: Persist portable link definitions

`lunapack.yml` SHALL contain link definitions as project-owned intent separate
from resolved source commits, selected-file inventories, ownership, and content
digests. Commands that read and write project configuration SHALL preserve
schema-valid links they do not modify. Existing version-1 configurations that
omit `links` SHALL remain valid and SHALL be interpreted as having no links.

#### Scenario: Preserve links during an unrelated configuration change

- **WHEN** a user modifies a source, remapping, variable, trust entry, or requested pack through the CLI
- **THEN** LunaPack preserves every schema-valid link definition in `lunapack.yml`

#### Scenario: Read existing configuration without links

- **WHEN** LunaPack reads a valid version-1 project configuration that omits `links`
- **THEN** it treats the project as having no configured links without requiring migration

### Requirement: Register a local pack source

The `luna sources add local <name> <path>` command SHALL add an existing local directory to the `sources` collection in the current directory's `lunapack.yml`. The recorded source SHALL contain the supplied unique name, identify its type as `local`, and retain a path relative to the project directory. LunaPack SHALL reject empty or duplicate source names, absolute source paths, unavailable directories, and duplicate local source paths.

#### Scenario: Add an existing local source

- **WHEN** a user runs `luna sources add local engineering-packs <relative-path>` for an existing directory after initialization
- **THEN** `lunapack.yml` contains one local source named `engineering-packs` with that relative path

#### Scenario: Reject an unavailable source path

- **WHEN** a user adds a local source whose relative path does not exist or is not a directory
- **THEN** LunaPack leaves project configuration unchanged and returns a non-success result

#### Scenario: Reject an absolute source path

- **WHEN** a user runs `luna sources add local engineering-packs <absolute-path>`
- **THEN** LunaPack leaves project configuration unchanged and returns a non-success result

#### Scenario: Reject a duplicate local source

- **WHEN** a user adds a local source whose name or path is already recorded in `lunapack.yml`
- **THEN** LunaPack leaves project configuration unchanged and returns a non-success result

### Requirement: Register a Git pack source

The `luna sources add git <name> <repository-url>` command SHALL add a named Git source to the current directory's `lunapack.yml`. It SHALL accept optional `--ref <branch-tag-or-commit>` and `--path <repository-relative-path>` arguments, canonicalize a supplied symbolic ref and safe base path before persistence, and reject duplicate names, embedded credentials, invalid or ambiguous refs, unsafe paths, or a fingerprint already configured under any name. A missing ref SHALL retain existing workspace remote-HEAD behavior. The command SHALL preserve existing configuration when arguments, source resolution, or project state are invalid.

#### Scenario: Add a Git source with a branch and path

- **WHEN** a user runs `luna sources add git shared-packs <repository-url> --ref main --path packs` after initialization and `main` resolves as a branch
- **THEN** `lunapack.yml` contains one Git source named `shared-packs` with the repository URL, `refs/heads/main`, and normalized `packs` path

#### Scenario: Add a Git source with defaults

- **WHEN** a user runs `luna sources add git shared-packs <repository-url>` after initialization
- **THEN** `lunapack.yml` contains one Git source named `shared-packs` with that repository URL and no explicit ref or path

#### Scenario: Reject a duplicate Git source

- **WHEN** a user adds a Git source whose normalized fingerprint equals an existing configured source under another name
- **THEN** LunaPack identifies the authoritative existing source and leaves project configuration unchanged

### Requirement: Configure global managed-target remapping

`lunapack.yml` SHALL support an optional `remap` mapping with optional `directories` and `files` mappings. Each mapping key SHALL be a manifest-declared project-relative target path and each mapping value SHALL be a non-empty project-relative destination path that resolves within the project directory. A directory mapping SHALL match the complete declared directory or a descendant, and a file mapping SHALL match only its exact declared file target. Invalid, absolute, or escaping paths SHALL make the project configuration invalid.

#### Scenario: Configure an ADR directory mapping

- **WHEN** `lunapack.yml` maps `docs/adr` to `docs/internal/01-architecture/decisions` in `remap.directories`
- **THEN** the configuration is valid and makes that mapping available to pack lifecycle commands

#### Scenario: Reject an unsafe remap destination

- **WHEN** a global remap destination is absolute or resolves outside the project directory
- **THEN** LunaPack rejects the configuration without changing project files or lock state

#### Scenario: Normalize Windows-style configuration paths

- **WHEN** project configuration uses `\` as a separator in a source, destination, or remapping path
- **THEN** LunaPack accepts the path and writes it to project configuration and lock state with `/` separators

#### Scenario: Prefer an exact file mapping

- **WHEN** global remapping declares both a directory mapping for `docs/adr` and a file mapping for `docs/adr/template.md`
- **THEN** the exact file mapping takes precedence for `docs/adr/template.md`

### Requirement: Manage global remapping through the CLI

`luna remap set <directory|file> <target> <newTarget>` SHALL validate and normalize both paths as project-relative paths, then create or replace the matching entry in `remap.directories` or `remap.files` in `lunapack.yml`. The command SHALL retain mappings in the other scope and reject unsupported scopes or unsafe paths without changing project configuration or lock state. `luna remap list` SHALL render all configured mappings. `luna remap rm <directory|file> <target>` SHALL remove the matching mapping and omit an empty `remap` configuration. Updating global remapping SHALL NOT relocate an already installed managed file.

#### Scenario: Configure a directory mapping through the CLI

- **WHEN** a consumer runs `luna remap set directory docs/adr docs/internal/01-architecture/decisions`
- **THEN** `lunapack.yml` records the normalized mapping in `remap.directories`

#### Scenario: Configure an exact file mapping through the CLI

- **WHEN** a consumer runs `luna remap set file docs/adr/template.md docs/adr/_template.md`
- **THEN** `lunapack.yml` records the normalized mapping in `remap.files` without removing directory mappings

#### Scenario: Reject an invalid CLI remapping

- **WHEN** a consumer supplies an unsupported scope or a path that escapes the project directory
- **THEN** LunaPack returns a non-success result without changing project configuration or lock state

### Requirement: Require valid project configuration

Commands that modify project configuration or packs SHALL require schema-valid `lunapack.yml` and `lunapack-lock.yml` in the current directory. They SHALL return a non-success result without modifying project files when required state is missing or invalid.

#### Scenario: Run a lifecycle command without a manifest

- **WHEN** a user runs `luna sources add`, `luna install`, or `luna uninstall` without valid configuration and lock state
- **THEN** LunaPack reports the missing or invalid state and does not create or remove project content

### Requirement: Initialize and preserve project variables

LunaPack SHALL interpret an omitted `variables` mapping as an empty collection and SHALL preserve schema-valid project variables while reading and writing configuration for lifecycle commands. `luna init` SHALL omit the optional mapping when no variables are configured.

#### Scenario: Initialize a project with variables support

- **WHEN** a user runs `luna init` in an unconfigured directory
- **THEN** the created `lunapack.yml` omits the optional `variables` mapping

#### Scenario: Preserve configured variables during installation

- **WHEN** a project containing schema-valid variables installs a pack
- **THEN** LunaPack retains the variables in `lunapack.yml`

### Requirement: List configured source names

`luna sources list` SHALL include each source's name, type, and existing
type-specific location details in configured precedence order. OCI entries
SHALL show registry and repository path. Ignored entries SHALL remain visible
and SHALL be marked `ignored locally` without source access.

#### Scenario: List local and Git source names

- **WHEN** a project contains named local and Git sources and the user runs `luna sources list`
- **THEN** each result shows its source name together with its type and path or repository details

#### Scenario: List an ignored OCI source

- **WHEN** a configured OCI source is ignored for the current project user
- **THEN** listing shows its name, `oci` type, registry/path, and local ignored
  state without contacting the registry

### Requirement: Register named remote pack sources

The `luna sources add git <name> <repository-url>` and `luna sources add github <name> <owner/repository>` commands SHALL require and persist a unique non-empty source name while retaining their ref, path, URL conversion, validation, and fingerprint-uniqueness behavior. GitHub shorthand SHALL accept exactly one owner and repository segment for `github.com`, reject hostnames and complete URLs, require `--ref`, and persist a normal Git source URL with a canonical ref. GitHub Enterprise repositories SHALL use the `git` variant.

#### Scenario: Add a named Git source

- **WHEN** a user runs `luna sources add git shared-packs <repository-url> --ref main --path packs`
- **THEN** `lunapack.yml` contains a Git source named `shared-packs` with the supplied URL, canonical ref, and normalized path

#### Scenario: Add a named GitHub source

- **WHEN** a user runs `luna sources add github public-packs lunarisdigitalsolutions/packs --ref main`
- **THEN** `lunapack.yml` contains a Git source named `public-packs` with URL `https://github.com/lunarisdigitalsolutions/packs.git` and ref `refs/heads/main`

#### Scenario: Reject invalid GitHub shorthand

- **WHEN** a user supplies a hostname, complete URL, missing ref, or value other than `owner/repository` to `luna sources add github`
- **THEN** LunaPack returns a non-success result without changing project configuration

#### Scenario: Reject a reused source name

- **WHEN** a user adds a remote source using the name of any configured source
- **THEN** LunaPack returns a non-success result without changing project configuration

### Requirement: Persist warning-gated script trust in explicit scopes

The `luna trust source <name>...` command SHALL accept one or more configured source names. `luna trust pack <id>... --source <name>` SHALL accept one or more bare pack IDs and bind each to the exact identity of the named configured source. Both commands SHALL support mutually exclusive `--project` and `--global` options. With neither option, trust SHALL default to local-user scope for the current canonical project directory.

Local-user and global-user trust SHALL be persisted atomically in `~/.lunapack/config.yml`; global-user trust SHALL apply to every project for that user. Project-scoped trust SHALL be persisted in `lunapack.yml`, but SHALL become effective only when the current user's settings contain an acknowledgement bound to the same canonical project directory and exact source identities. The trust command SHALL create that acknowledgement in the same confirmed operation. A project file copied or modified without this user acknowledgement SHALL not authorize scripts.

Before any trust mutation, LunaPack SHALL display a danger message explaining that trusted scripts run with the user's permissions and may exploit repository or source compromise, future pack versions, credentials, filesystem and network access, dependencies, or irreversible external side effects. LunaPack SHALL show the exact scope and source identities and require interactive confirmation. It SHALL fail closed when confirmation is declined or unavailable. It SHALL validate the complete invocation before writing either file, use ordinal trust matching, add no duplicates, and preserve unrelated settings and project configuration.

#### Scenario: Trust multiple configured sources

- **WHEN** a user confirms `luna trust source local-packs shared-packs` and both names identify configured sources
- **THEN** both exact source identities are present once in the current project's local-user trust record

#### Scenario: Trust multiple bare pack IDs

- **WHEN** a user confirms `luna trust pack dotnet-sdk dotnet-quality --source shared-packs`
- **THEN** both source-plus-pack-ID entries are present once in the current project's local-user trust record

#### Scenario: Persist project trust with user acknowledgement

- **WHEN** a user confirms a trust command with `--project`
- **THEN** LunaPack writes the declaration to `lunapack.yml` and a matching acknowledgement to that user's local-project settings

#### Scenario: Ignore unacknowledged project trust

- **WHEN** a project contains trust declarations that the current user has not acknowledged for the exact project path and source identities
- **THEN** LunaPack treats those declarations as untrusted

#### Scenario: Persist global-user trust

- **WHEN** a user confirms a trust command with `--global`
- **THEN** LunaPack writes the exact source identities or source-plus-pack-ID entries to global user settings for all projects

#### Scenario: Show danger before trusting

- **WHEN** a trust invocation is valid and would mutate trust
- **THEN** LunaPack shows the attack vectors, exact scope, and identities and writes nothing until the user confirms

#### Scenario: Reject version-specific trust

- **WHEN** a user runs `luna trust pack dotnet-sdk@2.0.0 --source shared-packs`
- **THEN** LunaPack returns a non-success result and leaves project trust unchanged

#### Scenario: Reject an unknown source atomically

- **WHEN** one value in a multi-source trust command does not identify a configured source
- **THEN** LunaPack returns a non-success result without adding or acknowledging any value from that invocation

#### Scenario: Reject non-interactive trust creation

- **WHEN** a trust command cannot obtain interactive confirmation
- **THEN** LunaPack returns a non-success result without modifying project or user settings

### Requirement: Persist blanket script denial in explicit scopes

LunaPack SHALL support a `deny.scripts` boolean policy in project-scoped trust, global-user trust, and project-local user trust. `luna trust scripts deny` SHALL set the policy to `true` and `luna trust scripts reset` SHALL remove it. Both commands SHALL support mutually exclusive `--project` and `--global` options and SHALL default to project-local user scope when neither option is present. Setting denial SHALL require no confirmation because it removes execution authority. Resetting denial SHALL show the selected scope, warn that retained source or pack grants can become effective again, require interactive confirmation, and fail closed without mutation when confirmation is declined or unavailable.

Project-scoped denial SHALL be portable in `lunapack.yml` and SHALL apply without a user acknowledgement because it cannot grant execution authority. Global-user and project-local user denial SHALL be stored atomically in `~/.lunapack/config.yml`. Source and pack grants SHALL remain stored while denial is active. `luna trust list` SHALL identify script denial in the selected scope independently from retained grants.

#### Scenario: Deny scripts for the current project user

- **WHEN** a user runs `luna trust scripts deny` without a scope option
- **THEN** LunaPack records script denial for that user and canonical project path without requesting confirmation

#### Scenario: Deny scripts in portable project configuration

- **WHEN** a user runs `luna trust scripts deny --project`
- **THEN** `lunapack.yml` contains `trust.deny.scripts: true` without creating a user acknowledgement

#### Scenario: Deny scripts globally

- **WHEN** a user runs `luna trust scripts deny --global`
- **THEN** the global-user trust record contains `deny.scripts: true` and applies across that user's projects

#### Scenario: List denial and retained grants

- **WHEN** a selected trust scope contains script denial and source or pack grants
- **THEN** `luna trust list` reports both the denial policy and every retained grant

#### Scenario: Reset denial after warning

- **WHEN** a user confirms `luna trust scripts reset` for a scope containing script denial
- **THEN** LunaPack removes only that scope's denial policy and preserves its source and pack grants

#### Scenario: Reject non-interactive denial reset

- **WHEN** `luna trust scripts reset` cannot obtain interactive confirmation
- **THEN** LunaPack returns a non-success result without changing trust settings

### Requirement: Remove a configured source safely

`luna sources rm <name>` SHALL remove the source with that exact case-sensitive name only when `lunapack-lock.yml` records no installed pack or link consumer for it. In the same atomic project-state update, Luna SHALL remove project-scoped source and pack trust entries bound to that source name. It SHALL retain trust entries and configuration for all other sources and SHALL not automatically remap consumers.

#### Scenario: Remove a source while others remain

- **WHEN** a user removes an unconsumed configured source and at least one configured source remains
- **THEN** Luna persists the source and associated trust removal, confirms
  success, and recommends `luna sources list` and `luna discover`

#### Scenario: Remove the last source

- **WHEN** a user removes the only configured source and it has no lock-file consumers
- **THEN** Luna persists the source and associated trust removal, reports that
  no sources remain, and recommends `luna sources add git <name>
 <repository-url>`

#### Scenario: Remove a source used by an installed pack

- **WHEN** an installed pack or link lock record names the requested source
- **THEN** Luna identifies each consumer and returns a non-success result without changing configuration, trust, lock state, or managed files

### Requirement: Validate workspace source fingerprint uniqueness

Every operation that loads, validates, or writes `lunapack.yml`, including source addition, link addition, pack installation or update, and source rename, SHALL reject duplicate normalized source fingerprints. Fingerprint uniqueness SHALL be limited to the effective source collection in one `lunapack.yml`.

#### Scenario: Reject manually duplicated sources

- **WHEN** a workspace configuration contains differently named sources with the same normalized fingerprint
- **THEN** LunaPack identifies both names and returns a non-success result before changing configuration, files, or lock state

### Requirement: Rename a configured source atomically

`luna sources rename <current-id> <new-id>` SHALL require a valid unused identifier and SHALL atomically update the source key, lock-file source references, link references, and workspace-level references while preserving the source fingerprint. Pack manifests SHALL remain unchanged because they use pack-local aliases. When a manually renamed source has one unambiguous fingerprint match to prior lock state, LunaPack SHALL request explicit approval before repairing references; ambiguous changes SHALL require the rename command.

#### Scenario: Rename a consumed source

- **WHEN** a user renames a configured source to a valid unused identifier
- **THEN** LunaPack updates every authoritative workspace reference and preserves every pack-local alias in one project-state transaction

#### Scenario: Reject a colliding rename

- **WHEN** the requested new identifier already exists
- **THEN** LunaPack returns a non-success result without changing configuration or lock state

#### Scenario: Reject an unknown source name

- **WHEN** a user runs `luna sources rm <name>` for a name that is not
  configured
- **THEN** Luna returns a non-success result without changing configuration,
  trust, lock state, or managed files

### Requirement: Register an OCI source without contacting it

`luna sources add oci <name> <registry-url> [--path <path>]` SHALL persist
`type: oci`, a normalized registry URL, and an optional normalized repository
path. It SHALL reject duplicate names/fingerprints, unsafe paths, embedded
credentials, and invalid endpoints before mutation. Registration SHALL require
no network availability or authentication.

#### Scenario: Add independent paths on one registry

- **WHEN** a user adds `company` at `https://lunapack.azurecr.io --path engineering`
  and `customer` at the same URL with `--path customers/acme`
- **THEN** both sources are saved independently without requesting credentials

#### Scenario: Normalize tolerant endpoint input

- **WHEN** a source URL includes a safe repository path and no explicit path
- **THEN** Luna separates the endpoint and normalized path in persisted state

#### Scenario: Reject conflicting embedded paths

- **WHEN** an embedded URL path disagrees with an explicit `--path`
- **THEN** Luna reports the conflict without guessing, contacting the registry,
  or changing configuration

### Requirement: Canonicalize OCI endpoint and path identity

OCI identity SHALL include the normalized endpoint and repository path.
Equivalent endpoints and safe path forms SHALL share a fingerprint, independent
of source name. Different paths SHALL remain distinct. Paths SHALL preserve
OCI-valid case/segment semantics and reject escaping, absolute, or invalid
repository components rather than silently changing repository identity.

#### Scenario: Reject an equivalent duplicate

- **WHEN** two sources have equivalent host casing, trailing separators, and
  normalized paths
- **THEN** Luna rejects the duplicate fingerprint even if their names differ

#### Scenario: Accept nested and empty paths

- **WHEN** sources use `security/packs`, a safe slash-normalized equivalent,
  or no path
- **THEN** Luna persists the canonical path or omits the empty path

### Requirement: Keep cache state out of project initialization

`luna init` SHALL create only the Luna project and lock documents. It SHALL NOT
create or modify the project-root `.gitignore` for generated cache state because
Luna-owned Git metadata is stored in the canonical user profile.

#### Scenario: Initialize without a gitignore

- **WHEN** `luna init` runs in a project without a root `.gitignore`
- **THEN** Luna creates project state without creating `.gitignore`

#### Scenario: Preserve an existing gitignore

- **WHEN** `luna init` runs with an existing `.gitignore`
- **THEN** Luna leaves every existing entry unchanged and does not add a
  `/.lunapack/` rule

### Requirement: Preserve local state across source rename

OCI source rename SHALL retain existing atomic configuration, lock, link,
and trust-reference semantics. It SHALL preserve ignore state for the same
fingerprint. Credentials bound to the old source name SHALL not silently become
credentials for the renamed source; later access SHALL resolve authentication
under the new identity.

#### Scenario: Rename a locked ignored OCI source

- **WHEN** `company` becomes `engineering`
- **THEN** lock references use `engineering`, the fingerprint and resolved digest
  remain unchanged, ignore state follows that identity, and no secrets are copied
  into project state

### Requirement: Persist lifecycle script policy in supported scopes

Project trust configuration SHALL support optional lifecycle-script settings for allowed environment variable names and timeout seconds. Global-user and canonical local-project user policy SHALL use a dedicated `<profile>/.lunapack/lifecycle-hook-policy.yml` sidecar, separate from `config.yml`. These settings SHALL configure runtime policy only and SHALL NOT grant script execution or override script denial.

#### Scenario: Configure project lifecycle script policy

- **WHEN** `lunapack.yml` contains `trust.scripts.allowedEnvironmentVariables` or `trust.scripts.timeoutSeconds`
- **THEN** LunaPack reads the values as project-scoped lifecycle script policy

#### Scenario: Configure global and local-project user policy

- **WHEN** the sidecar contains global policy or policy keyed by the canonical project directory
- **THEN** LunaPack reads the values in their respective scopes

#### Scenario: Keep policy separate from script authorization

- **WHEN** a scope configures lifecycle script policy without source or pack trust
- **THEN** that policy does not authorize any lifecycle script

#### Scenario: Preserve script denial

- **WHEN** a scope has script denial and also configures lifecycle script policy
- **THEN** script denial continues to prevent execution

### Requirement: Combine lifecycle script policy across scopes

LunaPack SHALL combine project, project-local user, and global-user lifecycle script settings. The effective allowed-variable set SHALL include the built-in platform allow-list and additions from every scope; the effective timeout SHALL be the smallest explicitly configured value, or 300 seconds when none is configured.

#### Scenario: Union allowed-variable additions

- **WHEN** a variable name appears in any one of the three policy scopes
- **THEN** it is included in the effective allowed-variable set

#### Scenario: Use the shortest configured timeout

- **WHEN** more than one scope specifies a valid timeout
- **THEN** LunaPack applies the smallest specified timeout

#### Scenario: Use the default timeout when scopes omit it

- **WHEN** all policy scopes omit `timeoutSeconds`
- **THEN** LunaPack applies a 300-second timeout

### Requirement: Validate lifecycle script policy values

Configured allowed-variable entries SHALL be unique, non-empty environment variable names without `=` or NUL characters. A configured `timeoutSeconds` SHALL be an integer from 1 through 1,800, inclusive. Invalid policy values SHALL make the containing configuration invalid before lifecycle script execution.

#### Scenario: Accept policy values at timeout boundaries

- **WHEN** configuration uses `timeoutSeconds: 1` or `timeoutSeconds: 1800` and valid variable names
- **THEN** lifecycle script policy is valid

#### Scenario: Reject an out-of-range timeout

- **WHEN** a policy configures a timeout below 1 or above 1,800 seconds
- **THEN** LunaPack rejects the containing configuration before executing a script

#### Scenario: Reject invalid or duplicate variable names

- **WHEN** a policy contains an empty name, a name with `=` or NUL, or a duplicate name
- **THEN** LunaPack rejects the containing configuration before executing a script

### Requirement: Preserve legacy user settings compatibility

LunaPack SHALL store user lifecycle-script policy outside `config.yml` so new policy settings do not make that existing user-settings document unreadable to older strict CLI readers. Updating policy SHALL leave `config.yml` unchanged and SHALL atomically preserve unrelated global and project records in the sidecar.

#### Scenario: Save user policy without changing legacy settings

- **WHEN** LunaPack saves global-user or local-project lifecycle-script policy
- **THEN** it writes the sidecar and leaves `config.yml` unchanged

#### Scenario: Preserve unrelated sidecar scopes

- **WHEN** LunaPack updates policy for one scope
- **THEN** it retains global policy and every other canonical project entry

### Requirement: Preserve portable project policy

Commands that read and persist `lunapack.yml` SHALL preserve a valid top-level
project `policy` object when that command does not edit policy. Initialization
SHALL omit the optional object, and an existing project configuration without
policy SHALL remain valid.

#### Scenario: Preserve policy during an unrelated source update

- **WHEN** a user adds, removes, renames, or configures a source in a project
  with valid policy
- **THEN** LunaPack retains the complete policy object in `lunapack.yml`

#### Scenario: Preserve policy during a pack update

- **WHEN** install or update persists new pack state in a policy-bearing project
- **THEN** LunaPack retains the policy rules and waivers without reinterpretation
  or default expansion

#### Scenario: Initialize without policy

- **WHEN** a user initializes a project
- **THEN** the generated version-1 `lunapack.yml` omits `policy`

#### Scenario: Load legacy configuration

- **WHEN** a valid existing configuration omits the optional project policy
- **THEN** loading and later state persistence succeed without a migration

### Requirement: Reject invalid policy atomically

Project-policy validation SHALL occur with normal project-state validation
before a configuration or lifecycle command mutates files. If policy is invalid,
LunaPack SHALL report the policy error and preserve `lunapack.yml`,
`lunapack-lock.yml`, managed files, and unrelated source or trust state.

#### Scenario: Reject policy and preserve state

- **WHEN** a lifecycle or configuration command loads a project with an invalid
  policy version, selector, mode, or waiver
- **THEN** LunaPack returns a non-success result without changing project state

#### Scenario: Validate all changes before persistence

- **WHEN** a configuration command would preserve valid policy but another
  requested change is invalid
- **THEN** LunaPack writes neither the requested change nor a partial
  normalization of policy

### Requirement: Decline trust confirmations by default

The confirmations for granting script trust and for resetting script denial SHALL
default to no. LunaPack SHALL show the default in the prompt and SHALL decline when
the user presses Enter or when the answer cannot be read.

#### Scenario: Press Enter at a trust confirmation

- **WHEN** LunaPack asks to confirm a trust grant or a denial reset and the user
  presses Enter
- **THEN** LunaPack returns a non-success result without changing trust settings

#### Scenario: Read no answer at a trust confirmation

- **WHEN** LunaPack asks for one of these confirmations and cannot read an answer
- **THEN** LunaPack returns a non-success result without changing trust settings
