---
status: accepted
date: 2026-12-28
decision-makers: LunaPack maintainers
---

# ADR-0135: Validate Opted-In Managed JSON Templates

## Context and Problem Statement

Raw Scriban substitutions can break configuration syntax or change its
structure. Existing packs rely on explicit Scriban enablement and, when
enabled, on the bytes produced by raw substitutions.

## Decision Drivers

- Preserve existing packs and lifecycle hook argument behavior.
- Validate the same rendered bytes for install, update, and dry run.
- Report the template location without exposing parameter values.
- Support the managed and native CLI builds with the same renderer.

## Considered Options

- Explicit managed-file JSON mode with a string helper.
- Infer the encoding from file extensions or interpolation positions.
- Serialize arbitrary Scriban values as JSON in the first version.

## Decision Outcome

Chosen option: "Explicit managed-file JSON mode with a string helper", because
the author knows whether each interpolation represents a string. The helper
uses the source-generated System.Text.Json serializer to return the complete
quoted value. Planning parses the bounded render output as strict JSON before
applying the file strategy or recording ownership.

### Consequences

- Existing packs keep raw output unless a selector opts in. Packs using the
  helper require a Luna CLI that supports it.
- The entire output is checked for valid JSON syntax. Authors decide where to
  encode strings, write literals, or use other Scriban expressions.
- Automatic encoding would make existing behavior depend on filenames or
  inferred syntax. Serializing arbitrary values would require a separate type
  mapping contract for Scriban objects and arrays.
- YAML scalar styles, indentation, and implicit types, and XML text, attribute,
  name, and character rules are future work requiring their own tests.

### Confirmation

Renderer tests parse the output and compare the resulting values with the
originals. CLI process tests exercise the helper in the native build and
check that failed install, update, and dry-run planning preserves project files
and state. Manifest tests verify the opt-in.

## More Information

- [ADR-0027: Require Explicit Template Rendering](0027-require-explicit-template-rendering.md)
- [Pack manifest reference](../../../developer/packs/reference/manifest.md)
