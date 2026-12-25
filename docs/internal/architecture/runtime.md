# Runtime Contracts

## Sources And Resolution

Local sources are project-relative directories. Git sources use a URL and may
select a branch or commit and a repository-relative path. Git discovery resolves
one commit before use, caches validated metadata in the canonical user-profile
project namespace, and records the commit in lock state. OCI sources use a
normalized HTTPS registry origin
and optional repository prefix. A direct, AOT-safe .NET HTTP adapter implements
the required OCI Distribution operations; domain models validate a single
ZIP-layer LunaPack artifact and record registry, repository, tag, manifest
digest, and content digest in lock state. Metadata reads are bounded, pagination
and bearer realms remain on the registry origin, and uploads stay within the
target repository. Luna resolves the current manifest digest before lookup,
then restores verified immutable pack material through a private operation
directory. The generated content is persisted separately and never replaces
fresh source resolution. Publication resolves the tag and verifies the
registry's manifest digest. Native credentials use Windows Credential Manager,
macOS Keychain, or Linux Secret Service through isolated platform adapters.
See [ADR-0084](adr/0084-use-oci-distribution-artifacts-for-pack-releases.md).

Catalog browsing excludes invalid candidate packs and preserves valid
candidates when another source fails. Typed per-source failures remain visible;
all-active-source failure is nonzero. The catalog applies Semantic Version
precedence, then configured source order for ties. OCI registry-wide discovery
may be incomplete when catalog enumeration is denied. Explicit and locked IDs
resolve directly to known repositories without requiring a global catalog.

A release can replace the same version of earlier pack IDs through `replaces`.
Resolution follows these redirects within one source identity and never reads a
failed OCI redirect lookup as "no redirect". State-saving commands persist the new
ID in the project transaction; browsing hides replaced releases. See
[ADR-0119](adr/0119-redirect-renamed-packs-from-the-new-release.md).

Every configured source normalizes into a source fingerprint: a Git
fingerprint combines a sanitized repository identity, a canonical ref, and a
normalized base path; an OCI fingerprint combines its normalized registry
origin and repository prefix; a local fingerprint uses a canonical
project-relative path. `lunapack.yml` may contain at most one source per
fingerprint; loading, validating, and writing configuration all reject a
duplicate. Adding a Git or GitHub source resolves a supplied short ref through
`git ls-remote` to its complete form and rejects an ambiguous match before the
fingerprint or ref is persisted.

Source-kind behavior is registered explicitly behind narrow capabilities in
the composition root. Serialization, identity, catalog, diagnostics,
publishing, links, policy, and command workflows select only the capability
they own rather than sharing one universal provider. Registration uses
compile-time-visible keys and concrete instances so Native AOT does not need
assembly scanning, reflection, or dynamic activation. `SourceIdentityNormalizer`
remains the shared identity facade even when provider-specific normalization is
behind the registry.

Git transport policy resolves `git.allow-insecure-transport` before each Git
network operation. The default denies `http://` and `git://`; explicit opt-in
allows only the configured insecure protocol and emits one sanitized warning
per source per CLI operation. Process-level protocol settings also block
`url.*.insteadOf` rewrites from secure URLs to either plaintext transport.
Before a secure network operation, the process runner asks Git to resolve the
effective repository URL in the same `-C` repository context as the operation,
without contacting it. It then adds URL-specific
`http.<url>.followRedirects=false` and `http.<url>.sslVerify=true` settings for
the effective HTTPS destination. A separate non-network Git invocation verifies
both values before the requested operation starts. Inherited command-scope Git
configuration that overrides either value causes the operation to fail closed.
`GIT_ALLOW_PROTOCOL` is replaced with a mode-specific protocol allowlist, and
`GIT_SSL_NO_VERIFY` and inherited repository-selection variables such as
`GIT_DIR`, `GIT_WORK_TREE`, and `GIT_INDEX_FILE` are removed. Redirects remain
disabled even when the target is HTTPS; consumers must configure the final
HTTPS URL. URL-specific configuration keys omit credentials and do not alter
source identity.
The `file` protocol is allowed only when the originally configured location is
an absolute local filesystem path. Network sources cannot rewrite to `file`,
UNC paths, or hosted `file://` locations.

For opted-in HTTP operations, the Git process resets inherited
`credential.helper` values. This does not suppress credentials embedded in
source URLs or supplied through `http.extraHeader` and proxy configuration.
Those are residual risks of the explicit plaintext exception.

Git checkout is preceded by a bounded, batched `git check-attr` query against the
selected commit's index. This evaluates nested repository attributes, macros,
global and system attribute files, and repository-info attributes rather than
parsing `.gitattributes` independently. Any effective `filter` assignment that
could invoke a smudge process fails before checkout. `GIT_LFS_SKIP_SMUDGE` is
also set as defense in depth, so remote Git content cannot delegate network
access to Git LFS or another configured smudge transport. Repository URLs
containing credentials, query, or fragment components are rejected because Git
URL-specific configuration cannot reliably bind security controls to them.
The checkout policy builds its index in an operation-specific temporary file;
the real worktree index remains unchanged until Git performs the requested
checkout. Bounded Git output is marked and rejected before ref, path, manifest,
or link parsing when any required data was truncated.
Effective URLs are checked for trailing Git line termination, invalid UTF-8
replacement characters, surrounding whitespace, and raw backslashes before
either the URL or its security configuration is used. URL-specific settings
bind to the exact validated HTTPS text rather than a .NET-normalized form. Git
remote-helper and option-like locations are rejected before process dispatch.

Pack manifests may declare Git sources under pack-local aliases. After graph
resolution, the external-source planner collects only aliases referenced by
selected managed files, groups equivalent fingerprints, and maps them to an
existing or proposed authoritative workspace source name. Missing groups use
one all-or-nothing consent decision. Materialization resolves each group to an
immutable commit in a private operation directory and shares content for equal
fingerprint-and-commit pairs. External content never becomes a pack catalog and
never supplies lifecycle scripts.

OCI authentication is operation-scoped and source-bound. Anonymous access is
attempted first; an authentication challenge can select a native credential,
one interactive prompt, or optional ACR identity. Native entries are keyed by
canonical project, configured source name, registry origin, and repository
prefix. Bearer challenges must use an HTTPS realm on the registry origin;
cross-origin realms are rejected before sending credentials. Generic OCI
transport has no Azure identity dependency.
User-local source ignores are keyed by the same configured identity and gate
browsing, resolution, links, materialization, credentials, and publishing
before source access.

Manifest and lock documents are deserialized into typed CLI models before the
CLI validates required fields, semantic versions, paths, hashes, selector and
strategy combinations, and source provenance. The JSON schemas remain the
published contract reference; runtime validation does not load a reflective
schema engine. Git pack source identity and provenance URLs are compared by
normalized repository identity, while configured ref and repository-relative
path must still match. OCI lock provenance must agree with the configured
registry identity and verified manifest/content digests. Project-state writes
report model-validation issues with the affected configuration or lock-file name.

Resolution builds one exact graph from requested roots and composite
references. It rejects unavailable packs, cycles, and conflicting versions
before lifecycle planning. A resolved graph has one version per pack ID.

`lunapack.yml` can contain an independently versioned project policy. Version
1 lives above `trust` and reduces authority rather than granting it. Runtime
state validation checks the policy version, typed selectors, modes, waiver
subjects, and calendar expiration. `ProjectPolicyEvaluator` derives location
identities through `SourceIdentityNormalizer`; display names never participate
in a match. Findings are deduplicated by rule and canonical subject and differ
only in severity when enforcement changes from report to block.

Lifecycle entry points evaluate configured source and selected script-mode
policy before catalog resolution, source approval, trust authorization, or
mutation. Update availability performs the same pre-access check. External
Git requirements are checked before transport authorization and ref
resolution. Luna Links check their bound source and effective Git ref before
the source provider lists or materializes content. A blocking policy result
cannot be overridden by `--scripts run`, source or pack trust, or interactive
confirmation. Missing external sources are checked again after graph-level
planning so proposed additions cannot bypass policy before consent.

Link resolution remains outside pack catalogs and dependency graphs. It binds
an exact configured local or Git source name, evaluates selectors, and snapshots selected
regular-file bytes before planning. Local snapshots prevent live source changes
from separating hashed bytes from copied bytes. Git snapshots resolve one
immutable commit, enumerate regular blobs without requiring `pack.yml`, and
materialize only selected content.

Git link snapshots use the operating system's user cache, keyed by configured
source identity and commit. Cache metadata and bytes are untrusted: reuse
requires exact identity and commit evidence plus blob-ID verification. Invalid
or incomplete entries are repaired or rejected before project mutation.
When selected bytes are missing, the provider fetches the resolved commit into a
disposable repository, sparse-checks out only missing paths, verifies and caches
their blobs, then removes the workspace before project mutation.

## Planning And Ownership

Install and update resolve the full graph, bind parameters, evaluate managed
file conditions, render managed files only when their manifest selector opts
into UTF-8 Scriban templates, and preflight target actions.
Root-nearest parameter declarations control requiredness and enum values; all
same-name declarations retain their type and scalar-or-multi-select shape.
Multi-select enums resolve as ordered unique string arrays from repeated CLI
input, project variables, composite bindings, defaults, or prompts. Composite
bindings set hidden transient values unless a root declares the parameter.

The restricted condition parser handles literal-left membership independently
from Scriban. The shared strict renderer adapts resolved arrays once for
`features contains "docker"` across managed files, instructions, and script
arguments. Binding, condition, and rendering failures remain preflight errors.

The planner supports copy, backup, skip, and merge actions. Shared targets
require merge strategies for every owner. The lock document records final
rendered bytes as SHA-256 digests. Managed-file strategy implementations own
their update action, merge algorithm, adoption semantics, persisted section
evidence, and uninstall behavior behind one explicit registry. Installation,
validation, update, and lifecycle orchestration select a registered strategy
instead of repeating the type and method matrix.

After pack-specific resolution, pack graphs adapt to managed roots. Links emit
managed roots directly. Explicit owner kinds keep pack and link ownership
separate while one ordinal target map rejects cross-root collisions. Links do
not enter parameter, template, strategy, lifecycle-hook, dependency, or trust
behavior.

Pack lifecycle planning emits immutable typed hooks in dependency-first event
order and manifest declaration order. Instruction files are confined to the
copied operation snapshot, decoded as strict UTF-8, optionally rendered with
resolved parameters, and parsed into literal introductions and H2/H3 steps.
Script arguments render before authorization. Every script is authorized before
the dispatcher executes or displays any prepared hook; instructions never enter
the script trust boundary.

Script policy loads project, project-local user, and global-user denial before
script mode or trust evaluation. Any denial dominates and records every origin
in project, local-user, global-user order. Authorization returns denied-hook
diagnostics without resolving commands. The lifecycle service emits all denial
warnings before dispatching retained instructions or mutating managed files.
Project-policy enforcement is a separate, earlier boundary: blocking findings
stop the plan, while report-only findings continue into the existing trust and
script-denial path. Active exact waivers remove only their matching rule and
subject from the blocking set.

## Transactions And Safety

Dry runs perform resolution and preflight without mutation. A transaction
snapshots changed files and restores them if an action or paired state save
fails. Uninstall removes unreachable unchanged copy targets and recorded
section-merge regions, while retaining line and JSON merge targets. Missing
targets generate warnings but do not prevent state cleanup. The invocation-scoped
Spectre.Console boundary writes command output, guided instructions, and
lifecycle diagnostics at a
user-selected minimum level. Info output is plain; verbose, debug, warning, and
error output has colored level prefixes. Long-running catalog and lifecycle
commands show status spinners. Source trust is established by consumer
configuration and preserved through provenance, not by pack manifests.

Pack install and update restore each recorded created-file, snapshot, and
created-directory entry independently. Expected filesystem failures do not stop
later entries; the transaction returns every unresolved project-relative path
and reason. The lifecycle diagnostic retains the original operation error,
states that the project may be partially changed when rollback is incomplete,
and keeps the command non-zero. Complete rollback retains the original failure
without the partial-change warning. Manifest and project-state restoration
remain independent, and durable recovery copies remain a separate decision.
Uninstall, managed-file move, and link rollback paths are outside this
behavior's current scope.

Version-1 project and user-settings schemas accept optional `deny.scripts` and
optional trust grant collections. Omitted denial and explicit `false` mean no
restriction; acknowledgements remain positive-only. Project and pack
initialization use AOT-registered required-property projections, while later
normal store writes retain canonical full-model serialization.

Strict audit builds project-policy inputs from current configuration and lock
provenance, including pack, link, and external-source records. It performs no
source access. Report-only and waived findings remain diagnostics; active
blocking findings join managed-file drift under strict exit code `2`. Invalid
policy remains an operation error with exit code `1`. `--fail-fast` applies
only to managed-target scanning after the complete policy evaluation. Text and
JSON output use the same `StrictAuditEvaluator` result, so findings and exit
codes cannot differ between formats.

Pre-mutation hooks run inside the transaction before managed-file changes;
post-mutation hooks run before paired state persistence. Hook failure or guided
instruction cancellation restores managed files and retained project-manifest
bytes. External script effects remain outside rollback. Dry runs validate and
report typed hooks without execution, consent prompts, or guided display.

Approved source additions remain candidate configuration until external Git
resolution, selector expansion, target collision checks, managed-file actions,
and lock cross-references all succeed. State-save failure rolls back managed
targets and discards candidate source configuration. Lock records map each used
pack alias to its workspace source, fingerprint, canonical ref, and commit;
external managed files also record source-relative and effective target paths.

## Cache And Operation Lifetime

Catalog Git sources retain validated metadata in a project-scoped user-profile
cache below `.lunapack/cache/git-sources`. Selected Git and OCI pack trees retain
verified generated material below `.lunapack/cache/pack-content/{git,oci}`. Git
identity includes a credential-free normalized repository, base and pack paths,
resolved commit, manifest identity, and format version. OCI identity includes
the normalized registry/repository, manifest and descriptor digests, selected
pack path, and format version. Online Git ref or OCI tag resolution always
precedes lookup, and current authorization, availability, and transport
policy are never cached. Invalid entries are misses, not stale fallback.

A cache hit restores through a private operation workspace and reruns the normal
manifest, content, policy, script, and provenance boundaries. Pack-defined Git
external content and cache misses use an access-restricted temporary sparse
repository; OCI misses use a confined temporary extraction. Disposal and every
handled failure prepare those workspaces for deletion. No restored cache tree,
pack-declared alias, fetched working tree, or extracted release becomes direct
lifecycle authority.

The cache location catalog owns the path contract for user-scoped project Git
metadata, legacy project metadata, immutable Git and OCI pack content, Git link
content, and Luna's Git discovery, operation, link, and OCI temporary roots.
Cache producers resolve those roots through shared authorities rather
than rebuilding platform or temporary paths. Kind-specific inventory entry
shapes and display names are explicit cache-location definitions behind that
catalog. Each producer also holds an
exclusive operation lease for its entry from the first related access or
workspace creation until final cleanup and disposal.

Lease buckets are fixed-hash, zero-content files outside recognized cache
entries. They are partitioned by cache kind and canonical root identity below a
sibling `.lunapack-leases` directory. The operating system releases file
sharing after normal disposal or process termination, so a stale workspace can
be reclaimed without trusting a PID or persisted active marker. The bucket set
is bounded per root and remains derived coordination state, never project
configuration, lock evidence, or source material.

Fixed cache entries wait for their bucket. New stages, quarantine entries, and
temporary workspaces choose another generated name if their bucket is already
held. A producer can therefore allocate these entries while holding a lease
without waiting on its own bucket or another producer. See
[ADR-0118](adr/0118-avoid-waiting-for-generated-cache-leases.md).

On first source cache use, Luna migrates matching legacy
`<workspace>/.lunapack/git-sources` entries to the user-profile namespace and
removes the legacy files. New project initialization does not create or modify
`.gitignore`.

## Workflow Guidance

The application-layer next-step advisor classifies a validated workspace from
configured sources and requested root packs. Typed command outcomes select up to
three ordered recommendations; a separate renderer escapes and writes them.
Guidance never executes commands, changes exit codes, or treats dry runs as
completed state transitions.

Source removal normalizes configured and lock-referenced sources into
fingerprints and refuses to remove a source while `lunapack-lock.yml` still
records an installed pack or its external content as a consumer. Once no
consumer remains, removal atomically clears source configuration and project
trust bound to that name; requested roots, immutable lock evidence, and
managed files remain. Source rename atomically replaces the configuration key
together with every trust and lock-file reference in one project-state
transaction, leaving pack-local aliases untouched. State loading therefore
accepts resolved source identities that are no longer configured, while
ordinary state writes continue to validate configured source matching.
Source, rename, and uninstall writes use the narrow unavailable-source path.

Ignoring a source changes only per-project user settings. The configured
sequence and lock evidence remain untouched. Required resolution of ignored
locked provenance fails with unignore guidance instead of selecting another
source.

Link install, update, uninstall, and forced removal use the same transaction
boundary as managed pack files. Configuration, lock evidence, and file actions
commit together; failed state persistence restores prior bytes. Link uninstall
removes lock ownership and managed files but retains configuration, while forced
removal also deletes configuration. Command-scoped target remapping is applied
after link target mapping so lock evidence retains declared and effective paths.
Existing version-1 project and lock files may omit `links` and load as empty
collections.
