# Pack scope, taxonomy, and naming

Use these practices to make packs easier to discover, combine, review, and
maintain. They are authoring guidance, not additional manifest rules. LunaPack
does not require a taxonomy value, and catalog folders do not change pack
identity or resolution.

The maintained LunaPack catalog follows the [pack ID schema](#name-packs-with-the-id-schema)
and the [flat folder rule](#keep-the-catalog-flat) on this page. Use them in
your own catalog when you want the same predictability.

## Scope one coherent capability

A pack should provide one coherent repository capability. Atomic does not mean
one file: a pull-request validation workflow may need a workflow file,
configuration, and instructions while still representing one capability.

Split a pack when a part:

- is useful on its own;
- has different consumers, maintainers, or release cadence;
- needs a different trust or ownership policy; or
- has independent update or uninstall expectations.

Keep related content together when separating it would hide one lifecycle or
make the pieces unusable alone. Scope is a design judgment, not a validation
threshold.

## Use taxonomy as authoring vocabulary

These terms help authors discuss pack scope without becoming required manifest
types:

| Concept    | Typical responsibility                               | Example ID                   |
| ---------- | ---------------------------------------------------- | ---------------------------- |
| Primitive  | One independently useful capability                  | `docs-markdownlint-config`   |
| Adapter    | A connection between capabilities                    | `husky-lint-staged`          |
| Profile    | A tested policy set for one concern or ecosystem     | `lint-staged-dotnet-quality` |
| Foundation | An opinionated repository baseline spanning concerns | `dotnet-repository`          |

A pack may reasonably fit more than one concept as it evolves. Classify it by
its declared content, dependencies, parameters, and lifecycle behavior rather
than forcing a label into the manifest. These words describe a pack in
conversation and review. They do not appear in pack IDs or in folder names.

## Name packs with the ID schema

A pack ID is lowercase kebab-case and has this shape:

```text
{family}-{capability}[-{variant}]
```

| Part         | Meaning                                                                      | Example                                                    |
| ------------ | ---------------------------------------------------------------------------- | ---------------------------------------------------------- |
| `family`     | The area the pack belongs to, taken from the fixed list below                | `dotnet` in `dotnet-sdk-10`                                |
| `capability` | What the pack provides, named after the tool or outcome consumers search for | `gitignore` in `repository-gitignore`                      |
| `variant`    | Optional. Tells siblings apart or names a compatibility fact that was tested | `mit` in `repository-license-mit`, `10` in `dotnet-sdk-10` |

### Families

The family list is fixed. Adding a family is a catalog decision, not a choice
made while naming one pack.

| Family         | Use it for                                                                                                               | Example ID                |
| -------------- | ------------------------------------------------------------------------------------------------------------------------ | ------------------------- |
| `repository`   | Files any repository needs, whatever its stack: ignore rules, editor settings, licence, commit rules, contribution guide | `repository-editorconfig` |
| `docs`         | Documentation content, document templates, written guidelines, and documentation linting                                 | `docs-madr-template`      |
| `sdlc`         | Lifecycle process material such as work-item templates, checklists, and playbook skills                                  | No public pack yet        |
| `dotnet`       | .NET SDK, build settings, C# code style, and .NET tooling                                                                | `dotnet-csharpier`        |
| `web`          | TypeScript, JavaScript, and browser front-end tooling                                                                    | `web-eslint-config`       |
| `github`       | GitHub Actions, community files, and GitHub Copilot                                                                      | `github-issue-forms`      |
| `azure-devops` | Azure Pipelines templates and Azure DevOps setup                                                                         | No public pack yet        |
| `azure`        | Azure infrastructure modules and Azure operational scripts                                                               | `azure-bicep-lint`        |
| `security`     | Scanning, software bills of materials, and vulnerability management                                                      | `security-disclosure`     |
| `release`      | Versioning, release notes, and publishing                                                                                | `release-notes`           |
| `ops`          | Running a system: monitoring, runbooks, and incident handling                                                            | No public pack yet        |
| `agent`        | Coding-agent setup that does not depend on one platform                                                                  | `agent-instructions`      |
| `lint-staged`  | lint-staged and its per-language tasks                                                                                   | `lint-staged-css`         |
| `husky`        | Husky and its hook integrations                                                                                          | `husky-lint-staged`       |
| `lunapack`     | LunaPack itself: authoring, CLI guidance, and test packs                                                                 | `lunapack-pack-authoring` |

The longest matching family wins: `azure-devops-pipeline-setup` belongs to
`azure-devops`, not to `azure`. The base pack of a tool family uses the family
name alone, so the packs that install the tools are `husky` and `lint-staged`.

### Reserved prefixes

Three prefixes are reserved for composites that people install directly. No
other pack may start with them.

| Prefix        | Use it for                                                          | Shape                           |
| ------------- | ------------------------------------------------------------------- | ------------------------------- |
| `foundation-` | One engineering area set up completely, such as hosting or delivery | `foundation-{family}-{area}`    |
| `starter-`    | A greenfield scenario: everything a new project of one kind needs   | `starter-{scenario}`            |
| `adopt-`      | One brownfield step that moves an existing project towards a target | `adopt-{family-or-area}-{step}` |

The prefixes apply to a new composite that sets up a whole area, scenario, or
step. A composite that bundles packs of one family keeps the family name, such
as `dotnet-repository` or `lint-staged-quality`. A composite that already has a
fitting family name is not renamed to a reserved prefix.

### Words to avoid

- Do not use `baseline` for a single pack, which is a pack that is not a
  composite. `editorconfig-baseline` became `repository-editorconfig`. The
  composite `github-open-source-baseline` keeps its ID.
- Do not use implementation words such as `primitive`, `adapter`, or
  `composite`. They describe how a pack is built, not what it gives the
  consumer.
- Do not use organization names. Source configuration carries publisher
  identity.
- Do not use vague terms such as `common`, `standard`, `default`, `utils`, or
  `all`.

Names identify the primary capability. They do not encode the dependency graph;
use tags and dependency inspection for secondary concepts.

### Choose a name for a new pack

1. Decide whether the pack is a composite that people install directly to set
   up a whole engineering area, a greenfield scenario, or a brownfield step. If
   it is, use the matching reserved prefix and skip the family step. Any other
   composite takes a family name.
2. Pick the family. Ask what a consumer must already use for the pack to make
   sense:
   - A pack that only works on one platform takes the platform family, even
     when it wraps another tool: `github-commitlint-workflow`. The one exception
     is `release-notes`: it works only on GitHub and takes `release`, the family
     that lists release notes.
   - A pack that plugs into `lint-staged` or `husky` takes that tool family:
     `lint-staged-csharp`.
   - A pack for one technology takes the technology family:
     `dotnet-vscode-workspace`.
   - A pack that fits any repository takes `repository`, or `docs` when its
     content is documentation.
3. Name the capability after the tool or outcome that consumers search for:
   `gitignore`, `madr-template`, `pull-request-gate-workflow`.
4. Add a variant only when a sibling exists or is likely, or when the pack
   selects tested behavior: `repository-license-mit`, `dotnet-sdk-10`.
5. Check that the ID is unique across every source your consumers configure.
   `luna search <term>` shows existing packs.

Keep an ID that already fits the schema. Do not rename a pack because another
name reads better; every rename costs consumers a migration.

## Keep the catalog flat

Every release lives directly below the catalog root:

```text
projects/packs/
  {pack-id}/
    {version}/
      pack.yml
```

- The folder name equals the manifest `id`. The version folder equals the
  manifest `version`.
- There are no category folders. The family is the first part of the ID, so an
  alphabetical listing already groups related packs.
- Keep every published version folder.

See [Pack catalog layout](../reference/catalog-layout.md) for how Luna discovers
releases and for the source-boundary behavior.

## Rename a pack with `replaces`

A renamed pack declares its earlier ID in `replaces`. Luna then redirects
consumers who still use the earlier ID, so the old folder can be removed.

```yaml
# projects/packs/repository-editorconfig/1.0.0/pack.yml
id: repository-editorconfig
version: 1.0.0
replaces:
  - editorconfig-baseline
```

This means `editorconfig-baseline@1.0.0` is now `repository-editorconfig@1.0.0`.

1. Rename at the existing versions. `replaces` applies only to the version that
   declares it, so every existing version of the old ID must exist under the
   new ID. A rename cannot be combined with a version bump.
2. Move each release with `git mv {old-id}/{version} {new-id}/{version}` so
   history is kept. Do not keep the old folders.
3. In each moved `pack.yml`, set the new `id` and add the old ID to `replaces`.
4. Leave managed content unchanged, including `merge:section` markers. Changed
   markers give consumers a duplicate section.
5. Update every reference to the old ID: composite dependencies, documentation,
   tests, fixtures, CI, publishing scripts, and project configuration.
6. Run `luna validate {new-id}@{version}` for every moved release, and check
   that `luna inspect {old-id}@{version}` reports the redirect.
7. Release later versions under the new ID without `replaces`. The matching
   version already records the rename.

After a second rename, the newest ID lists every earlier ID, because the
intermediate folder may be gone. A redirect never crosses sources, and two
packs may not replace the same ID and version in one source.

Redirects need a Luna CLI release that supports `replaces`. An older CLI does
not find the old ID in a local or Git source once its folder is removed, so
release the CLI before renaming maintained packs.

See [Rename a pack](../how-to/rename-a-pack.md) for validation failures and for
publishing a rename to an OCI registry.

## Review broad pack scope

Broad profiles and foundations can be useful when they represent a named,
tested adoption path. Review a pack for decomposition when it:

- contains more than one independently adoptable capability;
- spans more than two policy domains, such as build, security, and contribution
  governance;
- references more than seven direct child packs;
- includes a child with a different maintainer, trust boundary, or release
  cadence; or
- regularly attracts requests for only one of its parts.

These are review prompts, not limits. Keep a broad pack when its combined policy
is the useful product, but keep child packs independently inspectable and resist
adding unrelated policy merely because the name is broad.

## Compose only meaningful adoption paths

Publish a composite when the combination is repeatedly adopted as one policy
and order, parameter binding, conflict coordination, or lifecycle testing adds
value. Prefer documenting a multi-pack install when a combination only saves a
few install commands.

For a composite, use exact child versions, intentional declaration order, and a
name that communicates a stable contract distinct from its children. Evaluate
scope and versioning against the effective graph, not only the composite
manifest. See [Composition and lifecycle](composition-and-lifecycle.md) for the
implemented resolution and execution model.
