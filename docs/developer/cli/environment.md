# Environment and user settings reference

Luna reads a small set of environment variables for user settings, cache
placement, and lifecycle command resolution. Project behavior otherwise comes
from CLI input, version-1 YAML documents, and the user-local lifecycle policy
sidecar described below.

## Environment preflight

Run `luna doctor` before troubleshooting a command failure. The default
invocation is offline and still works when Luna preferences or project state
are unreadable. `luna doctor --network` additionally checks only configured
Git and OCI sources with bounded timeouts; see the
[command reference](commands.md#diagnose-the-environment) for status, exit,
credential, and cleanup behavior.

Doctor does not create missing profile or cache directories. For an existing
directory, its writability check creates one unpredictably named file with
create-new semantics, keeps exclusive access while writing and flushing it,
then explicitly removes it after disposal.
No project file is a probe target. A linked or reparse-point directory is
rejected rather than followed.

## Luna settings

| Variable                | Platforms | Default              | Behavior                           |
| ----------------------- | --------- | -------------------- | ---------------------------------- |
| `LUNAPACK_USER_PROFILE` | All       | Current user profile | Selects an alternate profile root. |

Luna stores local-user and global-user trust in
`<profile>/.lunapack/config.yml`. A non-empty `LUNAPACK_USER_PROFILE` replaces
the current user profile for settings, lifecycle sidecars, project Git
metadata, and immutable Git/OCI pack-content caches. It does not change the
selected workspace, Git link content cache, or process environment.
Source-ignore preferences are stored alongside it in
`<profile>/.lunapack/source-ignores.yml`.
Lifecycle script policy is stored in
`<profile>/.lunapack/lifecycle-hook-policy.yml`, separate from `config.yml`.

Use an isolated profile for automation:

```powershell
$env:LUNAPACK_USER_PROFILE = "$PWD/.ci-profile"
luna trust list
```

Do not share that directory between jobs with different trust boundaries. See
[Scripts and trust](trust-and-scripts.md) for stored scopes and
[Automation](../automation.md) for a complete noninteractive workflow.

## OCI registry authentication

Luna does not expose LunaPack-specific environment variables for OCI usernames,
passwords, tokens, or source selection. It tries anonymous access first. After
an authentication challenge, Luna checks the operating-system credential
store; an interactive command can prompt once and save validated credentials.
Credentials are scoped to the canonical project, source name, registry, and
repository prefix. They are not stored in project files or the Luna user
profile. There are no registry login or logout commands.

Noninteractive generic OCI and GHCR operations need credentials already present
in the runner user's native credential store. The corresponding
[publishing workflow packs](../advanced/publish-private-packs.md) require a
persistent Linux self-hosted runner. They do not consume `GITHUB_TOKEN` or
registry credential environment variables. For ACR, Luna can use Azure
Identity's `DefaultAzureCredential`, including the identity established by
`azure/login` with GitHub OIDC. Azure Identity follows its own configured
credential chain; Luna adds no registry-credential environment provider.

Credential-store availability depends on the operating system. Linux requires
the `libsecret` and GLib runtime libraries and an available Secret Service.
Windows Credential Manager limits the complete stored credential payload to
2,560 bytes. If a native store is unavailable or rejects a credential, Luna
reports that persistence failed and can use the validated credential only for
the current invocation; it never falls back to a plaintext file.

For ACR, Luna can also use Azure Identity's `DefaultAzureCredential` token
exchange when the registry challenges for authentication. Configure an
available Azure identity, such as a developer Azure CLI session or workload
federation in CI, with the required registry permissions. Generic OCI
registries do not invoke Azure Identity.

## Source cache

| Variable         | Platforms | Default    | Behavior                                                               |
| ---------------- | --------- | ---------- | ---------------------------------------------------------------------- |
| `XDG_CACHE_HOME` | Linux     | `~/.cache` | Absolute base for the Git link cache. Relative values use the default. |

Linux Git link content is stored below
`$XDG_CACHE_HOME/lunapack/sources/entries`, or
`~/.cache/lunapack/sources/entries` when the variable is empty. Windows uses
`%LOCALAPPDATA%\LunaPack\cache\sources\entries`; macOS uses
`~/Library/Caches/LunaPack/sources/entries`. `LUNAPACK_USER_PROFILE` does not
move these caches.

Ordinary Git pack sources use a project-scoped metadata cache below
`<profile>/.lunapack/cache/git-sources/<project-sha256>`, outside the
repository. Luna also keeps verified immutable pack material below
`<profile>/.lunapack/cache/pack-content/{git,oci}`. Git entries are selected only
after the configured ref resolves to an exact commit; OCI entries are selected
only after the tag resolves to an exact manifest digest. A hit is restored into
an isolated operation workspace and revalidated through the normal pack,
policy, script, and provenance paths. Credentials, trust decisions, and
transport-policy results are never persisted there.

Discovery and pack lifecycle work continue to use best-effort-cleaned private
roots below `<profile>/.lunapack/cache/tmp`. Legacy
`<workspace>/.lunapack/git-sources` entries are migrated and removed on use. See
[Understand Git source behavior](../advanced/git-source-behavior.md) for Git
identity, temporary paths, and default-branch reuse, and
[`luna cache`](commands/cache.md) for all cleanup locations.
`luna init` does not create or modify `.gitignore`. Use
[`luna cache info`](commands/cache.md) to inspect these
locations and `luna cache clean` or `luna cache prune --days <N>` to remove
inactive generated entries after confirmation.

## Lifecycle command lookup

Luna resolves lifecycle commands with the invoking process's `PATH`. On Windows,
it also uses `PATHEXT`; when `PATHEXT` is absent, `.EXE` is the default extension.
Authorized lifecycle scripts inherit the invoking process environment. Luna
warns with names of variables outside the effective allow-list, but scripts
still receive their values; remove unneeded credentials before running
untrusted hooks. The allow-list and per-hook timeout are configurable in project
and user policy. See [Lifecycle script policy](trust-and-scripts.md#lifecycle-script-policy).

Luna resolves `git` to an absolute executable from absolute `PATH` entries and
does not run a same-directory `git` executable from the selected workspace.
Doctor Git probes also remove inherited Git config/environment authentication
headers, isolate system and global Git config, and resolve SSH to an absolute
non-workspace executable with terminal prompting disabled.
Approved lifecycle processes inherit the invoking process environment, so
remove unneeded credentials before running untrusted hooks.

These host variables affect command lookup; they are not persisted in
`lunapack.yml` or `lunapack-lock.yml`.
