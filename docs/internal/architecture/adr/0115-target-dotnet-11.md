---
status: superseded by ADR-0119
date: 2026-12-05
---

# ADR-0115: Target .NET 11 for the CLI

## Context and decision

Build the CLI and its tests with .NET 11. Pin the SDK feature band in
`global.json` and use the framework's default stable language version (C# 15).
This updates the runtime choice in [ADR-0006](0006-establish-dotnet-quality-baseline.md);
its analyzer and test requirements still apply.

## Consequences

Contributors need the pinned SDK. Native archives remain self-contained.
Versioned packs that generate .NET 10 projects retain their own baseline.
Adopt newer language features where they clarify an existing contract; a
compiler upgrade alone does not justify rewriting working code.
