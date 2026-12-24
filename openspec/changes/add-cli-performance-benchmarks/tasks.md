# Tasks

## 1. Decision and capture mechanisms

- [x] 1.1 Verify that `GIT_TRACE2_EVENT` reaches the Git processes Luna starts.
- [x] 1.2 Verify that the Zot fixture logs every registry request.
- [x] 1.3 Record the decision and its relation to ADR-0114 in ADR-0121.

## 2. Harness

- [x] 2.1 Generate deterministic local, composite, Git and OCI fixtures.
- [x] 2.2 Measure wall time and peak memory for cold and warm samples in
      isolated state.
- [x] 2.3 Count Git processes and OCI requests per measured command.
- [x] 2.4 Write the versioned result with environment and fixture identity.

## 3. Comparison

- [x] 3.1 Define the result schema and validate results against it.
- [x] 3.2 Report counter scaling across tiers.
- [x] 3.3 Compare counters with the committed baseline and timings with an
      earlier result.
- [x] 3.4 Render the Markdown summary and the JSON comparison.

## 4. CI

- [x] 4.1 Add the report-only benchmark action after the sanity check.
- [x] 4.2 Run it on `linux-x64` for pull requests and on all runtime
      identifiers for pushes to `main`.
- [x] 4.3 Publish the artifact and job summary, and keep the latest `main`
      result as the timing baseline.

## 5. Validation and documentation

- [x] 5.1 Test statistics, parsers, schema, scaling detection, comparisons and
      workflow wiring with `node --test projects/cli/distribution/tests/*.test.mjs`.
- [x] 5.2 Run the harness twice on Windows and once on Linux and compare the
      counters.
- [x] 5.3 Compare Luna 1.11.0 with 1.12.0 to show that the per-file fetch of
      issue #142 is detected.
- [x] 5.4 Document usage, metric scopes, limits and gate criteria.
