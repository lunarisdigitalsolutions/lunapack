# Tasks

## 1. Decision and capture mechanisms

- [x] 1.1 Verify that `GIT_TRACE2_EVENT` reaches the Git processes Luna starts.
- [x] 1.2 Verify that the Zot fixture logs every registry request.
- [x] 1.3 Record the decision and its relation to ADR-0114 in ADR-0122.

## 2. Harness

- [x] 2.1 Generate deterministic local, composite, Git and OCI fixtures.
- [x] 2.2 Measure wall time and peak memory for cold and warm samples in
      isolated state.
- [x] 2.3 Count Git processes and OCI requests per measured command.
- [x] 2.4 Write the versioned result with environment and fixture identity.
- [x] 2.5 Reach external Git source fixtures over a local stand-in for SSH, so
      that fetches Git starts on its own succeed and are counted.
- [x] 2.6 Take every cold sample before the warm samples, bound each command
      by a timeout and the time budget, and rewrite the result while running.
- [x] 2.7 Record exit code, output and counters of failed commands.
- [x] 2.8 Note which command the time budget stopped and after how long.

## 3. Comparison

- [x] 3.1 Define the result schema and validate results against it.
- [x] 3.2 Report counter scaling across tiers.
- [x] 3.3 Compare counters with the committed baseline and timings with an
      earlier result.
- [x] 3.4 Render the Markdown summary and the JSON comparison.
- [x] 3.5 Report new failures apart from expected failures and from operations
      the time budget cut short, with the counters of the failed command.
- [x] 3.6 Escape result content in the summary.
- [x] 3.7 Report a run without samples, without compared counters or without
      operations the baseline expects as findings, and reject expected
      failures that name no text to match.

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
- [x] 5.3 Run Luna 1.11.0 and 1.12.0 against the local fixtures to show that
      the per-file fetch of issue #142 is detected.
- [x] 5.5 Simulate a hung command and a harness stopped from outside, and
      check that a result is written in both cases.
- [x] 5.4 Document usage, metric scopes, limits and gate criteria.
