# Pack catalog layout

A pack catalog may organize releases at any directory depth below its configured
source root. Luna recursively discovers `pack.yml` files and treats each
manifest's directory as that release's root.

## Flat layout

Place pack IDs directly below the source root. The maintained LunaPack catalog
uses this layout for every pack:

```text
packs/
  example-quality/
    1.0.0/
      pack.yml
      targets/
```

Name each folder after the manifest `id` and each version folder after the
manifest `version`. Keep every published version available. Files referenced by
a manifest remain relative to the version directory containing that manifest.

A flat catalog stays easy to scan when pack IDs start with their family, because
an alphabetical listing then groups related packs. See
[Pack scope, taxonomy, and naming](../explanation/scope-taxonomy-and-naming.md)
for the ID schema.

## Grouped layout

Luna also discovers releases below organizational directories:

```text
packs/
  tooling/
    lint-staged/
      integrations/
        example-lint-staged-css/
          1.0.0/
            pack.yml
            fragments/
              package.json/
                example-lint-staged-css.json
  ecosystems/
    dotnet/
      foundations/
        example-dotnet-repository/
          1.0.0/
            pack.yml
```

Directory categories do not create namespaces and do not affect resolution.
The manifest `id` and `version` remain authoritative, and dependencies continue
to reference pack IDs rather than directory paths.

Prefer the flat layout. Categories add a second classification that consumers
never see and that can disagree with the pack ID. If you group a catalog anyway,
avoid empty categories and limit classification depth so release paths remain
readable.

## Source boundary

Configure the common catalog root as the source rather than registering each
category separately:

```powershell
luna sources add local engineering ./packs
luna discover
```

This lets dependencies resolve across the whole catalog through one source
identity.
To publish only part of a catalog, configure that subtree as the source root;
manifests outside it are not discovered.

## Raw and composite packs

A pack is composite when its manifest contains one or more `packs` references;
otherwise it is raw. Directory names do not affect this classification.
`luna discover` and `luna search` show directly installable raw and composite
releases by default. Pass `--only-composites`, or set the corresponding CLI
preference, to hide raw packs.

A manifest can set `directInstallable: false` to reserve a release for use as a
composite dependency. Discover and search always exclude these releases, but
composite resolution, `luna validate`, and `luna inspect` still see them. See
the [`directInstallable` manifest field](manifest.md#direct-installability) for
its default and compatibility limits.

The maintained catalog sets `directInstallable: false` on a part that nobody
installs on its own, such as a script that only the publishing workflows use or
a one-line lint-staged task that `lint-staged-quality` covers. Follow these
rules:

- Hide a pack only when at least one directly installable pack depends on it.
  A hidden pack without such a pack cannot be installed at all.
- Keep every pack that is useful alone, and keep a pack installable when in
  doubt. See the [criteria](manifest.md#decide-whether-a-pack-is-directly-installable).
- Set the flag on every version of the pack. A newer hidden version does not
  hide an older installable one.

## Generated catalog

[CATALOG.md][catalog] lists every maintained pack: its latest
version, description, role, dependencies, and whether it is directly
installable. It also lists the earlier IDs from `replaces` with the pack that
each one redirects to.

The file is generated from the pack manifests. After you add or change a pack,
run:

```powershell
node scripts/packs/generate-catalog.mjs
```

Commit the result with the pack change. The pull request check runs
`node scripts/packs/generate-catalog.mjs --check` and fails when the file does
not match the manifests.

[catalog]: https://github.com/lunarisdigitalsolutions/lunapack/blob/main/CATALOG.md
