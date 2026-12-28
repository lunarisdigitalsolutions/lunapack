---
status: accepted
date: 2026-12-28
decision-makers:
  - LunaPack maintainers
---

# ADR-0132: Build the Website Catalog From Pack Manifests

## Context and Problem Statement

The site publishes hand-written references for some maintained packs.
Readers need to discover every public pack without maintaining a parallel
inventory or waiting for the browser to query GitHub.

## Considered Options

- Generate the catalog from manifests during the website build.
- Maintain a separate set of pack pages by hand.
- Fetch and resolve manifests in the browser.

## Decision Outcome

Generate the catalog from manifests during the website build. Reuse the
repository catalog reader to select the latest non-draft release and project
its metadata into transient website data. Docusaurus renders the catalog and
one searchable detail route per pack. Dependency-only packs are discoverable
through their consumers and search; the main list contains installable packs.

The manifests own release facts. The website owns presentation and curated
selection guidance. Existing in-depth references remain in `docs/developer`.
Both website workflows rebuild for changes to the manifests or catalog tooling.

### Consequences

- The catalog is readable without JavaScript or a live connection to GitHub.
- Readers see the catalog as of the last approved website release.
- Install examples cover the default selection; other selections can expose
  more parameters. Luna remains authoritative for installation.

### Confirmation

Build the site and check its static routes and search index. Run the generated
starter and foundation examples against Luna's noninteractive dry run. Test
that a missing selection guide entry or a stale pack ID fails generation.
