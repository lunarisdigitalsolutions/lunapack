# Understand Git source behavior

Git pack sources use the installed Git client for remote access, keep catalog
metadata in the current user's project namespace, and reuse verified immutable
pack material after each required online ref resolution. Temporary repository
and lifecycle workspaces remain operation-local. Use these details when
diagnosing stale discovery, authentication, or disk usage. They are not
required for a first installation.

## Separate intent, resolved state, and cache

A configured source in `lunapack.yml` records its URL and optional `ref`,
repository `path`, and timeout. Installed pack records in `lunapack-lock.yml`
retain the exact resolved commit and source identity.

Luna stores catalog metadata below:

```text
<profile>/.lunapack/cache/git-sources/<project-sha256>/<source-fingerprint-sha256>.json
```

Each JSON entry contains source identity, resolved commit, remembered default
branch, discovered pack manifests, pack IDs, versions, and repository paths. It
does not contain a repository clone, selected pack files, or credentials. The
project hash derives from the canonical absolute project path, so different
workspaces do not share catalog entries. This project-scoped metadata cache is
separate from the user-level immutable pack-content cache and the Luna Links
cache. No repository file or `.gitignore` entry is required.

Deleting a Git-source metadata entry forces Luna to rebuild it on the next
source query. Treat the user-profile cache as untrusted generated content.
When Luna encounters the former
`<workspace>/.lunapack/git-sources/<source-hash>.json`, it migrates that entry
to the user-profile cache and removes the legacy file.

## Resolve refs and discover manifests

Luna first resolves the configured `ref` to an exact commit with
`git ls-remote`. A source without `ref` resolves remote `HEAD` and remembers its
default branch. Later queries try that remembered branch directly. If a
repository changes its default branch while the previous branch still exists,
Luna continues following the previous branch. Configure an explicit `ref` when
default-branch changes must not alter or strand source behavior.

When the resolved commit equals the cached commit, Luna reuses cached catalog
metadata. When it changes or no valid cache exists, Luna performs discovery in
a temporary repository:

1. Initialize an empty repository.
2. Fetch the exact commit with depth one and `--filter=blob:none`.
3. List paths recursively below the configured source `path` with `git ls-tree`.
4. Read candidate `pack.yml` blobs with `git show`.
5. Validate each manifest against file paths listed in that tree.
6. Replace the project-local catalog metadata entry.

Invalid manifests are excluded from the catalog. Discovery reads manifest blobs
and tree paths; it does not check out every repository file.

## Materialize one selected pack

Installing, updating, validating, or inspecting selected content needs pack
files rather than catalog metadata. The ref is resolved online before content
reuse. A matching entry is keyed by credential-free normalized repository
identity, configured base path, selected pack root, exact commit, and cache
format and lives below:

```text
<profile>/.lunapack/cache/pack-content/git
```

Luna verifies the complete entry and restores it into a private workspace. A
valid hit avoids the repository fetch and sparse checkout, but not current
transport authorization, authoritative manifest comparison, normal pack
validation, policy checks, script approval, or provenance recording. Equivalent
HTTPS, SSH, and scp forms can share an entry only when their normalized
repository identity agrees. Credentials and transport-security decisions are
never cache keys or cached values. If resolution, authentication, or source
access fails, Luna does not fall back to older cached bytes.

On a miss, Luna creates another temporary repository, fetches the exact resolved
commit with depth one and blob filtering, limits a sparse checkout to the
selected pack path, checks out detached `FETCH_HEAD`, validates the content,
and atomically publishes a new immutable entry. Repository-root packs exclude
the checkout's `.git` metadata from both publication and operation snapshots.
Luna then copies the selected pack content into its protected operation snapshot
before planning files or hooks.

Discovery workspaces use:

```text
<profile>/.lunapack/cache/tmp/git/<guid>
```

Pack, hook, and external-content operations use:

```text
<profile>/.lunapack/cache/tmp/ops/<guid>
```

Normal completion and handled failures remove these directories on a
best-effort basis. A terminated process or cleanup failure can leave a stale
workspace. Run [`luna cache info`](../cli/commands/cache.md) to inspect every
documented location and its inactive or active entries. Use `luna cache clean`
or `luna cache prune --days <N>` to remove inactive generated entries after
confirmation. Active work is skipped, and Luna never selects unrelated children
or paths outside its documented cache roots.

Fetch depth, partial-clone filtering, sparse-checkout patterns, detached
checkout, cache naming, and temporary roots are fixed. Source URL, `ref`,
repository `path`, and `timeoutSeconds` are consumer-controlled.

Before checkout, Luna resolves the effective Git `filter` attribute for every
path in the selected commit and rejects any value that would run a smudge
process. This includes nested attributes, inherited attribute files, attribute
macros, and Git LFS. Store pack files as regular Git blobs; Luna does not follow
external smudge endpoints during materialization. This check uses a temporary
Git index and does not replace the index used for the actual checkout.

## Require secure transport

Luna rejects Git network operations that use `http://` or `git://` by default,
before connecting to the remote. HTTPS, SSH, scp-style, and local repositories
remain available. Git configuration that rewrites a secure source to `http`
or `git` is blocked as well.

To keep using a legacy plaintext source, set
`git.allow-insecure-transport` to `true` with `luna config`. For example:

```powershell
luna config set git.allow-insecure-transport true --global
```

Use `--project` or `--user-project` for a narrower scope. Project settings
override user-project settings, which override global settings; an explicit
`false` blocks plaintext transports even when a broader scope enables them.
The value applies to all insecure Git sources in its effective scope, not one
source. Luna warns once for each opted-in insecure source used during a CLI
operation. Prefer switching the source to HTTPS or SSH, then remove the
preference or set it to `false`.

Luna resolves Git `url.*.insteadOf` rules without contacting the remote, then
applies its HTTPS policy to the resulting URL. It requires certificate
verification and disables redirects for every secure HTTPS operation, including
an HTTPS-to-HTTPS rewrite. `GIT_SSL_NO_VERIFY` and URL-specific
`http.sslVerify=false` cannot disable verification. If inherited Git
configuration would override the enforced redirect or certificate setting, Luna
fails before network access.

A remote that redirects, including to another HTTPS URL, will fail; configure
its final HTTPS URL instead. This prevents an HTTPS source from redirecting to
plaintext HTTP.

## Authenticate through Git

Luna starts the `git` executable directly. It does not add authorization
headers, implement login or token refresh, choose a credential helper, or keep a
separate credential store. Git selects authentication from the source URL and
available user or process configuration, including HTTPS credential helpers,
SSH configuration and agents, and environment-based Git settings. For an
opted-in `http://` source, Luna disables configured Git credential helpers.
This does not remove credentials embedded in a URL or credentials supplied by
`http.extraHeader` or proxy configuration. Do not use plaintext HTTP for private
repositories.

A full Git source can use an HTTPS, SSH, scp-style, or absolute local repository
URL without a query or fragment. UNC paths and hosted `file://` locations are
not supported. GitHub shorthand is converted to an HTTPS URL, so it follows
HTTPS rather than SSH authentication. Test access with the same
operating-system user and environment that will invoke Luna. Unattended jobs
must configure noninteractive Git authentication before running Luna.

Repository locations cannot begin with `-` or contain leading or trailing
whitespace. HTTPS locations cannot contain raw backslashes. Luna validates
scp-style user and host syntax before running Git so a source cannot be
interpreted as a Git command option. Git remote-helper syntax, such as
`ext::command`, is not supported.

Luna captures bounded Git output and reports curated guidance for failed
commands instead of echoing raw Git errors. Git configuration and external
process tracing can still expose credentials. Avoid secrets in source URLs,
manifests, command arguments, or committed project state, and redact captured
logs before sharing them.

See [Add a pack source](../sources.md) for setup,
[Automation](../automation.md) for CI isolation, and the
[Threat model](../threat-model.md) for credential boundaries.
