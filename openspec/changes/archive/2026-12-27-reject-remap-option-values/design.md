# Design

## Decisions

Use the existing option-as-value validator for both remap options. Mappings
whose source begins with a dash are expressed with a leading `./`; the mapping
resolver normalizes this prefix. Authoring commands retain their existing rules.
