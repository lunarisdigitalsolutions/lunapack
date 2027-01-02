# Architecture Decision Records

Create a new architecture decision record from the [MADR-based template](template.md). Add every accepted record to this index with a short decision summary.

| ADR                                                                                    | Decision                                                                                                     |
| -------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| [ADR-0001](0001-organize-documentation-by-audience.md)                                 | Organize documentation by its product, internal, developer, or pitch audience.                               |
| [ADR-0002](0002-enforce-repository-documentation-quality.md)                           | Enforce Markdown linting and structured-file formatting through local quality gates.                         |
| [ADR-0003](0003-govern-changes-with-openspec.md)                                       | Use OpenSpec to govern planned capability changes and their documentation impact.                            |
| [ADR-0004](0004-adopt-version-1-local-manifests.md)                                    | Adopt version-1 local manifests and schemas.                                                                 |
| [ADR-0005](0005-protect-local-managed-files.md)                                        | Protect user-owned local managed files.                                                                      |
| [ADR-0006](0006-establish-dotnet-quality-baseline.md)                                  | Establish the .NET testing and quality baseline.                                                             |
| [ADR-0007](0007-standardize-dotnet-build-and-schema-tooling.md)                        | Standardize the .NET build and schema-validation toolchain.                                                  |
| [ADR-0008](0008-abstract-filesystem-access.md)                                         | Abstract filesystem access for isolated unit testing.                                                        |
| [ADR-0009](0009-adopt-madr-adr-template.md)                                            | Adopt MADR as the repository ADR template.                                                                   |
| [ADR-0010](0010-adopt-repository-local-code-review-agent.md)                           | Provide a repository-local Copilot agent for evidence-based code reviews.                                    |
| [ADR-0011](0011-use-local-csharpier-tool.md)                                           | Use a repository-local CSharpier tool for staged C# formatting.                                              |
| [ADR-0012](0012-use-scoped-copilot-coding-instructions.md)                             | Use scoped Copilot instructions linked to maintainer coding guidance.                                        |
| [ADR-0013](0013-adopt-system-command-line.md)                                          | Use System.CommandLine for CLI syntax and parser validation.                                                 |
| [ADR-0014](0014-adopt-source-dispatched-pack-catalog.md)                               | Use source-specific browsing and deterministic Semantic Versioning resolution.                               |
| [ADR-0015](0015-install-bundled-engineering-packs.md)                                  | Install bundled packs and restore repository-specific overlays manually.                                     |
| [ADR-0016](0016-split-portable-configuration-from-resolved-lock-state.md)              | Split portable configuration from resolved lock state.                                                       |
| [ADR-0017](0017-bind-pack-parameters-before-rendered-ownership.md)                     | Bind graph parameters once and record rendered content as ownership.                                         |
| [ADR-0018](0018-plan-strategy-aware-pack-updates.md)                                   | Plan strategy-aware pack update before a single transactional commit.                                        |
| [ADR-0019](0019-use-installed-git-for-pack-sources.md)                                 | Use installed Git with immutable cache and lock provenance for pack sources.                                 |
| [ADR-0020](0020-use-plural-sources-cli-command.md)                                     | Use a plural source-management command and list configured sources.                                          |
| [ADR-0021](0021-prioritize-composite-root-parameter-contracts.md)                      | Prioritize root contracts and bind hidden transient parameters.                                              |
| [ADR-0022](0022-adopt-audience-local-diataxis-documentation.md)                        | Organize current documentation by audience and Diataxis purpose.                                             |
| [ADR-0023](0023-validate-cli-locks-before-runtime-builds.md)                           | Validate all CLI runtime lock data before runtime-specific builds.                                           |
| [ADR-0024](0024-publish-developer-docs-with-docusaurus.md)                             | Publish canonical developer docs through Docusaurus and GitHub Pages.                                        |
| [ADR-0025](0025-separate-pitch-decks-by-audience.md)                                   | Publish separate business and technical LunaPack pitch decks.                                                |
| [ADR-0026](0026-name-the-lunapack-cli-luna.md)                                         | Name LunaPack's CLI and consumer release assets Luna.                                                        |
| [ADR-0027](0027-require-explicit-template-rendering.md)                                | Require explicit template rendering for managed files.                                                       |
| [ADR-0028](0028-isolate-invalid-pack-candidates.md)                                    | Isolate invalid pack candidates from catalog browsing.                                                       |
| [ADR-0029](0029-provide-cli-option-shorthand-aliases.md)                               | Provide stable, command-scoped shorthand aliases for CLI options.                                            |
| [ADR-0030](0030-use-spectre-console-for-cli-output.md)                                 | Use Spectre.Console for CLI output and diagnostics.                                                          |
| [ADR-0031](0031-require-pack-attribution-and-interactive-parameters.md)                | Require pack attribution and interactive parameter metadata.                                                 |
| [ADR-0032](0032-apply-lifecycle-roots-incrementally.md)                                | Apply lifecycle roots incrementally while preserving compatible lock entries.                                |
| [ADR-0033](0033-add-optional-pack-classification-tags.md)                              | Add bounded optional tags for pack catalog classification.                                                   |
| [ADR-0034](0034-default-catalog-results-to-latest-release.md)                          | Default catalog results to the latest release with bounded history overrides.                                |
| [ADR-0035](0035-skip-installed-roots-in-multi-pack-installs.md)                        | Skip installed roots in multi-pack installs and provide version guidance.                                    |
| [ADR-0036](0036-record-declared-and-effective-managed-targets.md)                      | Record declared and effective managed targets and require explicit relocation.                               |
| [ADR-0037](0037-canonicalize-persisted-project-paths.md)                               | Canonicalize persisted project and lock paths with forward slashes.                                          |
| [ADR-0038](0038-distribute-luna-through-github-npm-and-nuget.md)                       | Distribute Luna through GitHub Releases, npm, and NuGet.                                                     |
| [ADR-0039](0039-enforce-native-aot-cli-builds.md)                                      | Enforce Native AOT publishing with typed manifest validation.                                                |
| [ADR-0040](0040-secure-lifecycle-scripts-with-scoped-trust.md)                         | Superseded by ADR-0071.                                                                                      |
| [ADR-0041](0041-use-ephemeral-release-identities.md)                                   | Use ephemeral identities for release publication.                                                            |
| [ADR-0042](0042-exclude-build-metadata-from-release-tags.md)                           | Exclude SemVer build metadata from cross-registry Luna release tags.                                         |
| [ADR-0043](0043-verify-existing-release-assets-on-rerun.md)                            | Verify immutable GitHub Release assets and notes before resuming a rerun.                                    |
| [ADR-0044](0044-render-lifecycle-script-arguments.md)                                  | Render lifecycle script arguments before trust authorization and execution.                                  |
| [ADR-0045](0045-separate-open-source-access-from-services.md)                          | Keep open-source access separate from optional Lunaris commercial services.                                  |
| [ADR-0046](0046-centralize-contextual-cli-guidance.md)                                 | Centralize workspace-aware recommendation selection and rendering.                                           |
| [ADR-0047](0047-retain-lock-evidence-after-source-removal.md)                          | Retain installed lock evidence while revoking trust after source removal.                                    |
| [ADR-0048](0048-use-rm-for-configuration-removal-commands.md)                          | Use `rm` consistently for configuration-removal subcommands.                                                 |
| [ADR-0049](0049-separate-pack-authoring-validity-from-publication-readiness.md)        | Separate incremental manifest validity from publication readiness.                                           |
| [ADR-0050](0050-require-pack-attribution-for-catalogs.md)                              | Require author and license attribution for pack manifests and catalogs.                                      |
| [ADR-0051](0051-normalize-links-into-managed-root-lifecycle.md)                        | Normalize project-owned links into the shared managed-root lifecycle.                                        |
| [ADR-0052](0052-inherit-terminal-for-interactive-lifecycle-hooks.md)                   | Inherit terminal streams for lifecycle hooks in interactive sessions.                                        |
| [ADR-0053](0053-unify-ordered-lifecycle-hooks.md)                                      | Superseded by ADR-0055.                                                                                      |
| [ADR-0054](0054-use-semantic-cli-presentation-and-explicit-defaults.md)                | Use semantic CLI presentation and explicit safe defaults.                                                    |
| [ADR-0055](0055-extend-recoverable-lifecycle-hooks-through-uninstall.md)               | Extend recoverable lifecycle hooks through uninstall.                                                        |
| [ADR-0056](0056-normalized-source-fingerprint-authority.md)                            | Normalize source identity into one fingerprint authority for alias mapping and removal.                      |
| [ADR-0057](0057-resolve-template-paths-from-installation-plans.md)                     | Resolve managed-file template paths from condition-selected installation plans.                              |
| [ADR-0058](0058-represent-multi-select-enums-as-ordered-arrays.md)                     | Represent multi-select enums as ordered unique arrays validated at graph boundaries.                         |
| [ADR-0059](0059-treat-ignore-remaps-as-unowned-exclusions.md)                          | Treat `@ignore` remaps as unowned exclusions that preserve existing local files.                             |
| [ADR-0060](0060-make-script-denial-dominant.md)                                        | Make script denial dominant and monotonic across every applicable trust scope.                               |
| [ADR-0061](0061-separate-release-builds-from-instrumented-tests.md)                    | Separate strict Release builds from instrumented test coverage.                                              |
| [ADR-0062](0062-organize-cli-source-by-feature.md)                                     | Organize CLI source by feature with matching namespaces.                                                     |
| [ADR-0063](0063-organize-cli-tests-by-feature-and-scenario.md)                         | Organize CLI tests by feature and broader tests by scenario.                                                 |
| [ADR-0064](0064-ground-pack-examples-in-testable-catalogs.md)                          | Separate maintained consumer examples from synthetic pack-authoring workflows.                               |
| [ADR-0065](0065-organize-packs-by-release-and-payload-purpose.md)                      | Superseded by ADR-0066.                                                                                      |
| [ADR-0066](0066-organize-maintained-packs-by-family-and-role.md)                       | Superseded by ADR-0121.                                                                                      |
| [ADR-0067](0067-own-and-package-the-cli-changelog.md)                                  | Superseded by ADR-0068.                                                                                      |
| [ADR-0068](0068-publish-nuget-previews-from-main.md)                                   | Unify stable and preview CLI releases in one artifact-backed pipeline.                                       |
| [ADR-0069](0069-revalidate-git-source-cache-entries.md)                                | Superseded by ADR-0104.                                                                                      |
| [ADR-0070][adr-0070]                                                                   | Bind privileged workflows to trusted input provenance.                                                       |
| [ADR-0071][adr-0071]                                                                   | Reject filesystem aliases at snapshot and project mutation boundaries.                                       |
| [ADR-0072][adr-0072]                                                                   | Share parameter conditions across managed files and lifecycle hooks.                                         |
| [ADR-0073][adr-0073]                                                                   | Prefer stable tag releases over same-commit previews.                                                        |
| [ADR-0074][adr-0074]                                                                   | Evolve persisted YAML through tolerant optional fields and versioned migrations.                             |
| [ADR-0075][adr-0075]                                                                   | Superseded by ADR-0076.                                                                                      |
| [ADR-0076][adr-0076]                                                                   | Prompt parameters incrementally across active composite paths.                                               |
| [ADR-0077][adr-0077]                                                                   | Allow explicit noninteractive parameter resolution for dry-run previews.                                     |
| [ADR-0078][adr-0078]                                                                   | Align configurable update inputs and target remapping with installation.                                     |
| [ADR-0079][adr-0079]                                                                   | Validate direct Git pack references while preserving local diagnostics.                                      |
| [ADR-0080][adr-0080]                                                                   | Superseded by ADR-0107.                                                                                      |
| [ADR-0081][adr-0081]                                                                   | Inherit composite remaps and evaluate runtime hook state during ordered dispatch.                            |
| [ADR-0082][adr-0082]                                                                   | Require pack changelog entries only after the initial release.                                               |
| [ADR-0083][adr-0083]                                                                   | Evaluate explicitly marked composite parameter expressions as typed values.                                  |
| [ADR-0084][adr-0084]                                                                   | Use AOT-safe OCI Distribution artifacts for pack releases.                                                   |
| [ADR-0085][adr-0085]                                                                   | Bind registry credentials to configured source identities.                                                   |
| [ADR-0086][adr-0086]                                                                   | Preserve partial catalog results with typed source failures.                                                 |
| [ADR-0087][adr-0087]                                                                   | Keep source-ignore state in a per-project sidecar for settings compatibility.                                |
| [ADR-0088][adr-0088]                                                                   | Share changed-pack publishing behavior across registry workflow packs.                                       |
| [ADR-0089][adr-0089]                                                                   | Separate direct-pack root eligibility from dependency resolution.                                            |
| [ADR-0090][adr-0090]                                                                   | Version CLI JSON diagnostics behind explicit public DTOs.                                                    |
| [ADR-0091](0091-screen-pack-managed-content-for-hidden-unicode.md)                     | Screen pack-managed text for hidden Unicode with fail-safe, bounded diagnostics.                             |
| [ADR-0092][adr-0092]                                                                   | Keep one canonical Luna CLI skill across installation routes.                                                |
| [ADR-0093][adr-0093]                                                                   | Preserve modified targets removed by pack updates, with explicit removal.                                    |
| [ADR-0094][adr-0094]                                                                   | Diagnose environment blockers through opt-in, bounded project preflight checks.                              |
| [ADR-0095][adr-0095]                                                                   | Store bounded local lifecycle hook history in a user-local sidecar.                                          |
| [ADR-0096][adr-0096]                                                                   | Close redirected lifecycle output after cancellation.                                                        |
| [ADR-0097][adr-0097]                                                                   | Show complete lifecycle consent details at every log level.                                                  |
| [ADR-0098][adr-0098]                                                                   | Keep lifecycle environment warnings advisory and enforce per-hook timeouts.                                  |
| [ADR-0099](0099-define-strict-audit-exit-codes.md)                                     | Superseded by ADR-0124.                                                                                      |
| [ADR-0100](0100-confine-managed-file-audit-reads.md)                                   | Confine lock-backed managed-file audit reads to non-aliased workspace paths.                                 |
| [ADR-0101](0101-require-secure-git-transports-by-default.md)                           | Require secure Git transports by default with a scoped plaintext exception.                                  |
| [ADR-0102][adr-0102]                                                                   | Export versioned CycloneDX and SPDX inventories from stable lock evidence.                                   |
| [ADR-0103](0103-enforce-producer-side-pack-resource-budgets.md)                        | Enforce scoped resource limits at pack input and output producer boundaries.                                 |
| [ADR-0104](0104-require-authoritative-git-manifests.md)                                | Require authoritative Git manifests for online lifecycle decisions.                                          |
| [ADR-0105](0105-reject-aliases-in-local-link-trees.md)                                 | Reject filesystem aliases throughout local Luna Link source trees.                                           |
| [ADR-0106](0106-render-cli-changelog-from-canonical-source.md)                         | Render the canonical CLI changelog through a transient Docusaurus document.                                  |
| [ADR-0107](0107-run-cli-sanity-checks-across-native-matrices.md)                       | Run CLI lifecycle sanity checks across every native release and PR matrix RID.                               |
| [ADR-0108](0108-report-incomplete-pack-rollback.md)                                    | Attempt every pack install/update restore entry and report unresolved paths.                                 |
| [ADR-0109](0109-separate-project-policy-from-script-trust.md)                          | Separate portable project governance from grants and script authorization.                                   |
| [ADR-0110](0110-coordinate-safe-lunapack-cache-cleanup.md)                             | Superseded by ADR-0111.                                                                                      |
| [ADR-0111](0111-store-project-git-cache-in-user-profile.md)                            | Store project Git catalog metadata in canonical user-profile namespaces.                                     |
| [ADR-0112](0112-isolate-cli-pr-label-reruns.md)                                        | Isolate macOS and Windows CLI reruns to their matching pull request labels.                                  |
| [ADR-0113](0113-explicit-aot-provider-registration.md)                                 | Register narrow CLI variant providers explicitly for Native AOT.                                             |
| [ADR-0114](0114-gate-cli-sanity-operation-timings.md)                                  | Superseded by ADR-0122.                                                                                      |
| [ADR-0115](0115-target-dotnet-11.md)                                                   | Superseded by ADR-0120.                                                                                      |
| [ADR-0116](0116-run-cli-test-projects-concurrently.md)                                 | Superseded by ADR-0117.                                                                                      |
| [ADR-0117](0117-isolate-timing-sensitive-cli-tests.md)                                 | Run timing-sensitive CLI tests after the concurrent batch in CI.                                             |
| [ADR-0118](0118-avoid-waiting-for-generated-cache-leases.md)                           | Allocate generated cache paths without waiting for a held lease.                                             |
| [ADR-0119](0119-redirect-renamed-packs-from-the-new-release.md)                        | Redirect renamed packs through `replaces` and separate OCI redirect artifacts.                               |
| [ADR-0120](0120-pin-the-exact-dotnet-sdk-for-locked-restores.md)                       | Target .NET 11, pin the exact SDK and check lock alignment before locked restore.                            |
| [ADR-0121](0121-flatten-maintained-packs-and-name-them-by-family.md)                   | Keep maintained packs flat and name them `{family}-{capability}[-{variant}]`.                                |
| [ADR-0122](0122-report-cli-benchmarks-before-gating-them.md)                           | Keep sanity timing gates and add report-only CLI benchmarks with counter baselines.                          |
| [ADR-0123](0123-skip-redirects-for-packs-a-registry-never-contained.md)                | Publish a renamed pack without a redirect when the registry has no earlier repository.                       |
| [ADR-0124](0124-emit-strict-audit-findings-as-json.md)                                 | Emit strict audit findings as JSON and keep the strict exit codes 0, 1 and 2.                                |
| [ADR-0125](0125-give-foundation-composites-one-tier-parameter.md)                      | Give `foundation-` composites one `tier` parameter. Amended by ADR-0133.                                     |
| [ADR-0126](0126-run-security-scans-as-scripts-with-one-exit-contract.md)               | Run security scans as scripts in `eng/security/` with the exit codes 0, 1 and 2.                             |
| [ADR-0127](0127-keep-github-settings-in-files-and-apply-them-with-explicit-scripts.md) | Keep GitHub settings in files, and change GitHub only with a script and `-Apply`.                            |
| [ADR-0128](0128-keep-agent-rules-in-agents-md-and-ship-no-tool-server.md)              | Keep agent rules in `AGENTS.md` with pointers in tool files, and ship no tool server.                        |
| [ADR-0129](0129-compose-starters-from-released-parts-and-select-them-by-tier.md)       | Compose `starter-` composites from released packs; select parts by tier or parameter.                        |
| [ADR-0130](0130-emit-lifecycle-dry-run-plans-as-json.md)                               | Emit pack install, update and uninstall dry runs as versioned JSON plans.                                    |
| [ADR-0131](0131-test-the-native-binary-and-collect-coverage-on-one-platform.md)        | Run process tests on the published binary, and collect coverage on Linux x64 only.                           |
| [ADR-0132](0132-build-the-website-catalog-from-pack-manifests.md)                      | Generate public pack discovery and detail pages from manifests during the site build.                        |
| [ADR-0133](0133-let-the-web-foundation-choose-a-language.md)                           | Give the web foundation a second parameter, `language`, and keep web tool configuration in the `web` family. |
| [ADR-0134](0134-select-web-tests-by-file-name-and-environment.md)                      | Select web tests by file name, and run tests with outside dependencies only on request.                      |
| [ADR-0135](0135-validate-opted-in-managed-json-templates.md)                           | Encode strings and validate opted-in managed JSON templates before mutation.                                 |
| [ADR-0136](0136-export-local-edits-against-verified-pack-releases.md)                  | Export local edits as patches against verified pack releases.                                                |
| [ADR-0137](0137-keep-packs-directly-installable-by-default.md)                         | Keep maintained packs directly installable unless they have no use of their own.                             |
| [ADR-0138](0138-fail-dotnet-ci-without-tests-or-reviewed-scripts.md)                   | Fail .NET CI without executed tests or reviewed install scripts, and keep the name `release-notes`.          |
| [ADR-0139](0139-check-library-packages-before-trusted-publishing.md)                   | Check the .NET library archive and API before a separate NuGet publishing job.                               |
| [ADR-0140](0140-report-pr-dependency-licenses-in-the-actions-summary.md)               | Report advisory PR dependency licenses in the Actions summary with read-only access.                         |
| [ADR-0141](0141-check-brownfield-formatting-without-rewriting-files.md)                | Use read-only checks and marked sections for incremental repository adoption.                                |

[adr-0070]: 0070-bind-privileged-workflows-to-trusted-provenance.md
[adr-0071]: 0071-reject-filesystem-aliases-at-mutation-boundaries.md
[adr-0072]: 0072-share-conditions-across-pack-declarations.md
[adr-0073]: 0073-prefer-stable-tags-over-same-commit-previews.md
[adr-0074]: 0074-evolve-yaml-schemas-compatibly.md
[adr-0075]: 0075-select-conditional-pack-references-before-source-planning.md
[adr-0076]: 0076-prompt-parameters-across-active-composite-paths.md
[adr-0077]: 0077-allow-noninteractive-dry-run-parameter-resolution.md
[adr-0078]: 0078-align-update-input-and-remapping-options.md
[adr-0079]: 0079-validate-direct-git-pack-references.md
[adr-0080]: 0080-sanity-check-x64-cli-artifacts-across-operating-systems.md
[adr-0081]: 0081-inherit-composite-remaps-and-evaluate-runtime-hook-state.md
[adr-0082]: 0082-require-pack-changelogs-after-initial-release.md
[adr-0083]: 0083-evaluate-typed-composite-parameter-expressions.md
[adr-0084]: 0084-use-oci-distribution-artifacts-for-pack-releases.md
[adr-0085]: 0085-bind-registry-credentials-to-source-identities.md
[adr-0086]: 0086-preserve-partial-catalog-results.md
[adr-0087]: 0087-store-source-ignores-in-compatible-sidecar.md
[adr-0088]: 0088-share-changed-pack-publishing-across-workflow-packs.md
[adr-0089]: 0089-separate-direct-pack-roots-from-dependency-resolution.md
[adr-0090]: 0090-version-cli-json-diagnostics.md
[adr-0092]: 0092-keep-one-canonical-luna-cli-skill.md
[adr-0093]: 0093-protect-modified-targets-removed-by-updates.md
[adr-0094]: 0094-provide-read-only-environment-preflight.md
[adr-0095]: 0095-store-local-lifecycle-hook-history.md
[adr-0096]: 0096-close-lifecycle-output-streams-after-cancellation.md
[adr-0097]: 0097-show-lifecycle-consent-details-at-every-log-level.md
[adr-0098]: 0098-constrain-lifecycle-hook-environment-and-runtime.md
[adr-0102]: 0102-export-versioned-lock-inventories.md
