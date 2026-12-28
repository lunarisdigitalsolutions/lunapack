# Add JSON template encoding

## Why

Raw Scriban substitution can produce invalid JSON or let a string parameter
alter the surrounding document structure.

## What Changes

- Let managed-file selectors opt into JSON with `templateFormat: json` and
  `template: true`.
- Expose a `json.string` helper in opted-in templates and check the complete
  rendered document during planning.
- Keep ordinary copy, raw Scriban, and lifecycle hook rendering compatible.

## Capabilities

### Modified Capabilities

- `pack-template-rendering`: define JSON string encoding, output validation,
  and safe planning diagnostics.
- `manifest-schemas`: define the managed-file format field and its constraints.
- `pack-authoring`: expose the opt-in in managed selector add commands.

## Impact

- Delivers explicit JSON template encoding from the
  [product backlog](https://github.com/lunarisdigitalsolutions/lunapack/issues/153).
- Adds a CLI changelog entry and public authoring, manifest, and CLI guidance.
- Records the compatibility and validation decisions in an ADR. YAML and XML
  are deferred until their context rules have tests.
