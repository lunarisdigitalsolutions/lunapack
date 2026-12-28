# Design

## Explicit JSON mode

All managed-file selector kinds carry the manifest's chosen rendering mode into
the shared installation planner. JSON mode adds a Scriban `json` namespace to
that render only. A source-generated System.Text.Json contract serializes a
string as one quoted value. Missing variables, null and other value types do
not become strings. No file-extension or strategy heuristics select the mode.

## Validate bounded output during planning

Reuse existing source and output budgets, then parse the rendered bytes as a
single JSON value before target validation, merging, copying, or calculating
ownership evidence. Keep the rendered bytes. Use source or output positions
with fixed diagnostic text instead of emitting exceptions that can include
values. An unresolved managed-file path warning omits its input argument.

## Deferred contexts

YAML needs separate tests for plain, quoted, and block scalars, indentation,
and implicit typing. XML needs separate tests for text, attribute, and name
positions and for characters XML cannot represent. Neither is supported by
this mode.
