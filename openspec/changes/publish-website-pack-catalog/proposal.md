# Publish a website pack catalog

## Why

The website's maintained pack reference only covers packs with hand-written
pages. Readers need a way to choose among all public releases and find the
installation details for each one.

## What Changes

- Add a static catalog of directly installable public packs and a searchable
  detail route for each public pack, including dependency-only packs.
- Show versioned install examples and the parameters and relationships
  declared by the selected releases.
- Build from the repository manifests and rebuild for pack and tooling changes.

## Capabilities

### Modified Capabilities

- `developer-documentation-site`: Discover packs and inspect their releases
  on the developer website.

## Impact

- Developer documentation gains a link from the maintained pack reference.
- Internal documentation records the build and publishing decisions.
- Product requirements, CLI behavior, and manifest contracts are unchanged.
