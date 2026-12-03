---
status: accepted
date: 2026-12-01
decision-makers:
  - Lunaris Engineering
---

# ADR-0113: Register CLI Variant Providers Explicitly For AOT

## Context and Problem Statement

Configured sources, cache locations, and managed-file strategies are open
variant families in the CLI. Their behavior is currently selected through
repeated type and string switches in serialization, validation, catalog,
diagnostic, persistence, planning, and presentation workflows. Adding one
variant requires changes in unrelated consumers and leaves behavior free to
drift between those copies.

LunaPack publishes Native AOT executables. Runtime reflection, assembly
scanning, dynamic activation, and dynamically constructed provider graphs are
therefore not suitable registration mechanisms.

## Decision Drivers

- Keep one source, cache, or strategy implementation responsible for its
  variant-specific behavior.
- Add variants without editing unrelated orchestration workflows.
- Preserve explicit Native AOT compatibility.
- Keep registries narrow enough to preserve interface segregation and single
  responsibility.
- Preserve existing source fingerprints, serialized formats, cache contracts,
  and command syntax.

## Considered Options

- Register narrow providers explicitly by an internal variant key.
- Discover implementations through runtime reflection.
- Use one universal source-provider interface for every source-aware behavior.
- Keep repeated type and string switches in every consumer.

## Decision Outcome

Chosen option: "Register narrow providers explicitly by an internal variant
key," because it makes extension points visible and type-checked while keeping
registration AOT-safe.

Provider capabilities remain small and feature-owned. A source catalog
provider, source identity definition, source formatter, doctor probe, cache
location definition, and managed-file strategy are separate capabilities;
there is no universal source interface containing unrelated concerns.

`CliApplication` and other composition boundaries construct explicit provider
instances and immutable key maps. Registration does not scan assemblies, call
`Activator`, reflect over implementation types, or dynamically construct
generic implementations. Generated JSON and YAML metadata remains explicit in
source-generation contexts.

A provider registry may optimize closed lookup through a dictionary or
`FrozenDictionary`, but selection and extension remain compile-time explicit.
`ProjectSourceKind` is an internal runtime discriminator and does not replace
or serialize the public `type` field. `SourceIdentityNormalizer` remains the
single facade and authority for configured source identity.

Small switches over closed enums, protocol result values, or local presentation
maps remain acceptable when the set is owned by one cohesive type and does not
repeat provider knowledge across workflows.

### Consequences

- Good, because adding a variant changes its model, focused implementations,
  explicit registrations, and tests rather than unrelated consumers.
- Good, because all registration paths remain directly analyzable by Native AOT.
- Good, because variant-specific dependencies stay behind narrow capabilities.
- Good, because closed local mappings do not acquire abstraction overhead.
- Bad, because each new variant must update the explicit composition graph.
- Bad, because duplicate and missing provider registrations become executable
  configuration errors unless covered by startup or unit tests.

### Confirmation

Registry tests cover deterministic lookup and duplicate or missing
registrations. Contract tests cover every current source, cache location, and
managed-file strategy. Release tests and a Native AOT publish verify that no
runtime reflection or dynamic-code path was introduced. A source, cache, or
strategy addition must review its explicit generated-model and capability
registrations.

## Pros and Cons of the Options

### Register narrow providers explicitly by an internal variant key

- Good, because lookup is explicit, narrow, and AOT-safe.
- Good, because orchestrators depend on capabilities rather than concrete
  variants.
- Bad, because the composition root lists supported variants.

### Discover implementations through runtime reflection

- Good, because a new implementation can appear without a registration edit.
- Bad, because discovery is incompatible with the desired explicit Native AOT
  graph and hides dependencies.

### Use one universal source-provider interface

- Good, because selection has one registry.
- Bad, because every source implementation inherits unrelated serialization,
  I/O, trust, command, and transport responsibilities.

### Keep repeated switches in every consumer

- Good, because each workflow is locally visible.
- Bad, because new variants require synchronized edits across unrelated
  domains and allow inconsistent behavior.

## More Information

This decision extends [ADR-0014](0014-adopt-source-dispatched-pack-catalog.md),
[ADR-0039](0039-enforce-native-aot-cli-builds.md), and
[ADR-0056](0056-normalized-source-fingerprint-authority.md). It does not
supersede them.
