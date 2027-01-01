---
status: accepted
date: 2027-01-01
---

# ADR-0139: Check Library Packages Before Trusted Publishing

## Context and Problem Statement

The .NET library packs must produce a usable package on the first build.
Building a sample must be safe before a team chooses an ID, owns it on a
registry or authorizes a publisher. Existing repositories also need to be
able to adopt the workflow without installing sample code.

## Decision Drivers

- A local check needs no publishing rights.
- A reviewer can see exactly what will be uploaded.
- A compatible update preserves the public API of the latest stable release.
- The install makes no change to a registry or GitHub environment.

## Considered Options

- Build and publish together on each push to `main`.
- Rebuild a package after approval in a privileged job.
- Validate one archive and hand that artifact to a separate manual release job.

## Decision Outcome

`dotnet-library` owns the sample solution and its checks. `github-publish-nuget`
owns packaging for a single library and reuses the .NET CI restore and test
checks. Both are useful independently. Their starter only composes packs,
following [ADR-0129](0129-compose-starters-from-released-parts-and-select-them-by-tier.md).

The build job has read access. It checks the archive against an explicit file
list and produces a CycloneDX inventory. For a configured ID, the SDK compares
the package against the latest stable version on NuGet.org within the same
major version. A new major version allows an intentional break. The sample ID
never reaches the registry.

Only a manual request on `main` can enter the `nuget` environment. That job
uses trusted publishing and receives the checked artifact. It has no checkout
or build step. The environment's review policy and the registry authorization
remain with the repository owner.

### Consequences

- Consumers can inspect the package and inventory before granting approval.
- A configured package needs registry access during validation. An unavailable
  registry blocks the release.
- Prerelease channels, multiple target frameworks and other archive layouts
  require their own review of version and content checks.

### Confirmation

`scripts/packs/tests/github-publish-nuget.test.mjs` runs the build steps and
consumes a local package. It tests an unexpected file, an unavailable version
index, a duplicate release, and API removal across minor and major versions.
It checks the privileged job as workflow text and never requests a key.
