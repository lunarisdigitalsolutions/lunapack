---
status: accepted
date: 2026-12-29
decision-makers:
  - Lunaris Engineering
---

# ADR-0138: Fail .NET CI Without Executed Tests or Reviewed Scripts

## Context and Problem Statement

The packs `github-ci-dotnet`, `release-notes` and `azure-bicep-lint` run checks
and draft releases in repositories of consumers. Which results pass the .NET
pipeline, which npm install scripts may it run, and how are release notes
grouped and the packs named?

## Decision Drivers

- A green check means that tests ran on the commit.
- A pull request runs no dependency script that nobody reviewed.
- A release draft needs no custom script and no access to pull requests.
- A consumer finds a pack by the outcome that it provides.

## Considered Options

- Fail without an executed test, or accept a repository without tests.
- Follow `allowScripts` strictly, run `npm ci --ignore-scripts`, or run plain
  `npm ci`.
- Group release notes by label, or by the type in the pull request title.
- Name the pack `release-notes`, or `github-release-notes`.

## Decision Outcome

- The .NET pipeline fails unless TRX reports of the run count an executed test.
  Skipped tests and earlier reports do not count. A repository without a test
  project fails from the first pull request on.
- It runs `npm ci` with a pinned npm, `--strict-allow-scripts` and
  `--dangerously-allow-all-scripts=false`, after the locked NuGet restore. This
  applies with and without `web-npm-policy`.
- Release notes use the generator of GitHub, which groups by label.
- The pack keeps the name `release-notes`, as the one exception to the
  [platform family rule](../../../developer/packs/explanation/scope-taxonomy-and-naming.md#choose-a-name-for-a-new-pack).

### Consequences

- Good, because an empty test run or an unreviewed script cannot pass.
- Good, because approved install scripts still run.
- Bad, because a repository with an unreviewed script fails until someone
  approves or denies it.
- Bad, because a test step of the repository's own must write TRX reports.
- Bad, because a pull request without a label is listed under "Other changes".
- Bad, because the name `release-notes` does not say that it needs GitHub. A
  later rename needs `replaces`.

### Confirmation

`scripts/packs/tests/github-ci-dotnet.test.mjs` covers empty, skipped-only and
stale reports, and unreviewed, approved and denied install scripts.

## More Information

[Issue 264](https://github.com/lunarisdigitalsolutions/lunapack/issues/264)
asks for the three packs.
