# Approve pack-defined external sources

Review and approve additional Git sources when a pack selects external content
that is not already represented by an equivalent workspace source.

## Preview proposed sources

Run the exact pack release as a dry run before accepting its proposal. No pack
under `projects/packs` currently declares external Git content. To exercise this
flow against a pack you control, complete
[Use external Git files in a pack](../packs/how-to/use-external-pack-sources.md),
which creates, registers, validates, and previews a disposable example pack.

The plan shows each pack alias, normalized source identity, reused workspace
mapping, proposed source addition, and resulting file action. Check the
repository, canonical ref, base path, and selected targets before approval.

A dry run fetches the proposed content before you approve it. Luna puts it into a
temporary folder and removes that folder afterwards. To prevent any contact with
a repository, also during a dry run, deny it with a blocking
[project policy](../cli/configuration-reference.md#project-policy).

External-source approval is separate from lifecycle-script trust. Approving a
source permits Luna to add source configuration and read selected content; it
does not authorize scripts.

## Choose an approval path

Interactive installs and updates ask once for all conflict-free missing sources.
You can accept or decline the complete proposal. The prompt defaults to no:
pressing Enter declines it.

Luna groups requirements by normalized source fingerprint: repository URL,
canonical ref, and optional base path. Different pack aliases with the same
fingerprint share one checkout and one workspace source. If an equivalent
workspace source already exists, Luna reuses its configured name.

When Luna must add the source, a direct-root alias supplies the proposed name
before a transient dependency alias. Remaining ties use pack ID and alias in
ordinal order. An alias therefore does not guarantee the workspace source name.
Preconfigure an equivalent source when its project-facing name matters.

For reviewed automation, pass `--accept-sources`:

Add it to the reviewed install or update command. Do not use it before inspecting
the dry-run source proposal. Without an interactive terminal and without this
option, a command that needs a new source exits with code `1`.

Before approval, a real install or update resolves the declared ref with
`git ls-remote`, so it contacts the repository, but it does not fetch the content.
If the source is not approved, that install or update changes nothing. Luna
processes several named packs and links in order and stops there. Items that it
already completed in the same command stay changed.

This option accepts only conflict-free additions. It does not bypass Git
authentication, path validation, script trust, transaction handling, or a
source-name conflict.

## Review sources during updates

Update source approval and the preview behavior described here were added after
v1.13.0. Check the installed version and release notes before relying on them.

A new pack version, or a new version of one of its dependencies, can require
another source. `luna update` then asks for approval in the same way as
`luna install`:

```powershell
luna update example-documentation-standard --dry-run
luna update example-documentation-standard --accept-sources
```

Sources that `lunapack.yml` already configures need no new approval, and new
commits on an approved ref do not either. A different repository URL, ref, or
base path is a different source and needs approval. `luna outdated` never asks. It
reports the reason `external source approval required` when an installed pack
needs a new source without a newer version. It resolves the ref of that source but
does not fetch the content.

A source that no pack needs anymore stays in `lunapack.yml` and stays approved.
Remove it with `luna sources rm`.

## Resolve a source-name conflict

When a proposed source name already identifies a different source, configure
the required repository explicitly under another valid name, then retry:

```powershell
luna sources add git foundation-assets `
  https://github.com/example/foundation-assets.git `
  --ref REPLACE_WITH_REVIEWED_REF
```

Use the repository and ref printed by Luna instead of the placeholders above.
After installation, `luna audit` reports the approved workspace source,
fingerprint, ref, immutable resolved commit, and selected external files.

See [Understand Git source behavior](git-source-behavior.md) for repository
queries, temporary materialization, caching, and authentication.
