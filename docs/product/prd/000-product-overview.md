# Product Overview

## Vision

LunaPack helps platform teams distribute reusable engineering standards as
versioned packs instead of repeatedly copying repository foundations.

The long-term product is a governed foundation for documentation, tooling,
security controls, automation, infrastructure guidance, and AI context.

## Users

- Platform teams author and maintain reusable foundations.
- Project teams adopt approved packs and understand their ownership.
- Security and architecture teams distribute controls and guidance.

## Current Boundary

The CLI discovers, installs, updates, audits, and removes packs from local, Git,
and OCI sources. It can publish validated packs to configured OCI registries.
It records resolved state and manages file ownership. Project policy supports
reporting or blocking configured rules and scoped waivers; it is separate from
lifecycle script trust.

Hosted marketplaces, automatic migration, broader policy validation, and AI
agents remain product direction.

## Principles

- Packs are modular and composable.
- Sources are chosen by consumers and recorded in resolved state.
- Lifecycle changes are previewable and safe by default.
- Product growth must preserve reproducibility and clear ownership.
