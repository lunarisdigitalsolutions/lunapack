# `luna publish`

Publish a validated local pack to a configured OCI source.

## Syntax

```text
luna publish <folder> --target <source> [options]
```

## Arguments

| Argument            | Behavior                                              |
| ------------------- | ----------------------------------------------------- |
| `<folder>`          | Local pack-authoring directory containing `pack.yml`. |
| `--target <source>` | Configured OCI source name.                           |

## Options

| Option                      | Behavior                                          |
| --------------------------- | ------------------------------------------------- |
| `--allow-hidden-characters` | Continue after reviewing hidden Unicode findings. |
| `--workspace`, `-w`         | Select a project directory.                       |

## Behavior

Luna validates the complete authoring tree and pack manifest, applies finite
project resource limits and compiled safety ceilings, creates a pack archive,
and publishes a version tag to the target registry. Publication does not run
pack lifecycle hooks and does not change project configuration or lock state.
Consumers still resolve the published tag online, then may reuse verified pack
bytes from the user-profile OCI content cache only under the resolved immutable
manifest/config/content digests. Publication state is not written into that
consumer cache.

## Renamed packs

When `pack.yml` declares `replaces`, Luna also redirects each earlier ID:

1. It checks that every earlier ID has the same published version and that no
   other pack already replaces it. It then checks write access by uploading the
   redirect content without a tag. If a check fails, no release or redirect is
   published.
2. It publishes and verifies the new pack.
3. It adds a redirect to the repository of each earlier ID. The earlier release
   is not changed or deleted.

An earlier ID that was never published in the target source needs no redirect,
for example when you publish to a new registry. Luna skips that ID, publishes
the pack, and reports:

```text
'old' was never published in source 'registry', so no redirect was added.
```

Luna skips an earlier ID only when the registry reports that its repository is
unknown or has no tags. If the repository has tags but not this version, the
command fails, because a rename applies to the same version only. If you publish
the earlier release to this source later, run the command again with unchanged
content to add the redirect.

The credentials need push access to all of these repositories. Luna warns about
versions of an earlier ID that are not renamed yet. Draft packs cannot replace
published packs. Enable
[immutable tags](../../advanced/publish-private-packs.md) in the registry so that
two publishers cannot replace each other's redirects.

If a redirect fails after the pack was published, the command returns nonzero
and lists what is missing. Run it again with unchanged content to add the missing
redirects. See [Rename a pack](../../packs/how-to/rename-a-pack.md).

## Exit behavior

Invalid manifests, hidden-content findings, resource limit violations,
credentials, existing tags, or registry failures return nonzero and do not
publish a new artifact. The exceptions are the redirect failure and the repeated
run described under [Renamed packs](#renamed-packs).

## Example

```powershell
luna publish ./guidance --target registry
```
