---
status: accepted
date: 2026-12-24
decision-makers:
  - Lunaris Engineering
---

# ADR-0121: Flatten Maintained Packs and Name Them by Family

## Context and Problem Statement

ADR-0066 placed maintained packs below family and role folders such as
`tooling/lint-staged/integrations`. The folders carried information that the
pack IDs did not. A consumer who sees only an ID in `luna discover`, a lock
file, or a composite dependency could not tell which area `commitlint`,
`csharpier`, or `madr-template` belongs to. Authors had to choose both a folder
and a name, and the two could disagree. The role folders also used
implementation vocabulary (`components`, `integrations`, `profiles`) that
reasonable authors apply differently.

Pack IDs were matched exactly, so correcting a name broke every consumer.
Issue #194 adds the `replaces` manifest field, which redirects an earlier ID
to the renamed pack at the same version. That makes a one-time correction
possible without keeping the old folders.

## Decision Drivers

- Make the area of a pack visible wherever only its ID is shown.
- Give authors one naming decision instead of a folder decision and a name
  decision.
- Keep released versions and consumer installations working through a rename.
- Keep the private engineering catalog and the public catalog on one schema,
  because private packs depend on public ones.

## Considered Options

- Keep family and role folders and the existing IDs.
- Keep the folders and rename only the IDs.
- Flatten the catalog and put the family into the ID.

## Decision Outcome

Chosen option: "Flatten the catalog and put the family into the ID", because
the ID is the only classification consumers see and one rule is easier to
apply and review than two.

Maintained pack IDs are lowercase kebab-case and follow
`{family}-{capability}[-{variant}]`.

- The family comes from a fixed list: `repository`, `docs`, `sdlc`, `dotnet`,
  `web`, `github`, `azure-devops`, `azure`, `security`, `release`, `ops`,
  `agent`, `lint-staged`, `husky`, `lunapack`. The longest matching family
  wins. The base pack of a tool family uses the family name alone (`husky`,
  `lint-staged`).
- The prefixes `foundation-` (one engineering area), `starter-` (greenfield
  scenario), and `adopt-` (brownfield step) are reserved for composites that
  people install directly.
- `baseline` is not used for single packs, which are packs that are not
  composites. Implementation words such as
  `primitive`, `adapter`, and `composite` are not used in IDs.
- An ID that already fits is kept. Packs are not renamed for taste.

Maintained releases live at `projects/packs/{pack-id}/{version}/pack.yml`,
with no category folders. The folder name equals the manifest `id`.

A pack is renamed at its existing versions with `replaces`, and the old
folders are removed. Twelve public packs were renamed this way:

| Earlier ID                | ID                           |
| ------------------------- | ---------------------------- |
| `clean-code-guidelines`   | `docs-clean-code-guidelines` |
| `commitlint`              | `repository-commitlint`      |
| `csharp-guidelines`       | `dotnet-csharp-guidelines`   |
| `csharpier`               | `dotnet-csharpier`           |
| `editorconfig-baseline`   | `repository-editorconfig`    |
| `gitignore-baseline`      | `repository-gitignore`       |
| `license-mit`             | `repository-license-mit`     |
| `luna-cli`                | `lunapack-luna-cli`          |
| `madr-template`           | `docs-madr-template`         |
| `markdownlint-config`     | `docs-markdownlint-config`   |
| `prettier-config`         | `repository-prettier-config` |
| `vscode-dotnet-workspace` | `dotnet-vscode-workspace`    |

The rename of `luna-cli` changes one fact recorded in ADR-0092. The skill keeps
the identity `luna-cli` in its frontmatter, its Skills CLI name, and its target
`.agents/skills/luna-cli`. The LunaPack pack that installs it is now
`lunapack-luna-cli`, and the canonical source for release `1.0.0` is
`projects/packs/lunapack-luna-cli/1.0.0/targets/.agents/skills/luna-cli/`. The
single-owner rule and the rest of ADR-0092 are unchanged; an ownership check
must look for either pack ID in Luna project and lock state until a project has
been migrated.

### Consequences

- Good, because every listing of pack IDs is grouped by area without folders.
- Good, because a new pack needs one decision that a reviewer can check against
  a fixed list.
- Good, because earlier IDs keep resolving at every existing version.
- Bad, because the top level of `projects/packs` is a long list.
- Bad, because consumers on a Luna CLI without `replaces` support cannot find
  an earlier ID in a local or Git source after its folder is removed. CLI
  support must be released before this catalog change is merged.
- Bad, because documentation, lock files, and pinned URLs written before the
  rename show the earlier IDs and paths. Accepted ADRs and archived OpenSpec
  changes are historical records and are not rewritten.
- Bad, because released payload is immutable, so one installed document in
  `github-commitlint-workflow@1.0.0` still names the `commitlint` pack until
  its next version.

### Confirmation

Repository review confirms that every directory below `projects/packs` is a
pack ID that contains only version folders, that each folder name equals its
manifest `id`, and that each ID starts with a listed family or a reserved
prefix. Pack validation confirms that every release resolves its payload and
dependencies. For each renamed pack, `luna inspect {earlier-id}@{version}`
reports the redirect for every version that existed before the rename.

## Pros and Cons of the Options

### Keep family and role folders and the existing IDs

- Good, because nothing changes for consumers.
- Bad, because IDs such as `commitlint` and `csharpier` stay ambiguous and the
  folder remains the only classification.

### Keep the folders and rename only the IDs

- Good, because browsing by folder stays available.
- Bad, because authors still make two decisions that can disagree, and role
  folders keep the implementation vocabulary.

### Flatten the catalog and put the family into the ID

- Good, because the ID is the single source of classification.
- Bad, because it requires a one-time rename and a CLI that supports
  `replaces`.

## More Information

This decision supersedes ADR-0066. ADR-0065's immutable release roots and
payload-purpose directories remain in force. The authoring guidance is in
[Pack scope, taxonomy, and naming](../../../developer/packs/explanation/scope-taxonomy-and-naming.md).
The redirect behavior is specified by
[issue #194](https://github.com/lunarisdigitalsolutions/lunapack/issues/194).
