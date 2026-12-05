# CLI maintenance plan: .NET 11

Review against `79be4f7`. Work down the table; record evidence in the PR.

| Area                | Finding and change                                                                                                                                                                                   | Acceptance check                                                                                                                    |
| ------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| SDK and compiler    | The CLI targets .NET 10; native CI and the debugger hard-code its output path. Update the SDK, framework, dependency locks and active consumers together. Keep versioned consumer packs independent. | Locked restore, strict Release build, Debug launch and native CI on supported hosts.                                                |
| Robustness          | OCI version mapping uses a regex end anchor that permits a trailing newline; test invalid tags and both sides of the length limit before changing validation.                                        | Regression fails on the original code; valid tags including build metadata still round-trip.                                        |
| Performance         | Four link checks allocate the entire target file just to compute a digest. Look for an existing streaming hash implementation and preserve the digest contract.                                      | Existing link audit, plan and drift tests pass; the hashing path needs no file-sized buffer.                                        |
| Tests               | Separate unit, integration and security suites already exist. Review branch reports and OS-gated expectations against their contracts; add meaningful missing cases.                                 | Record scoped coverage, suite outcomes and which platforms actually ran.                                                            |
| Navigation          | The largest production leaf has 45 OCI files, including native credential storage. Group that cohesive responsibility; leave smaller features alone.                                                 | Namespaces match ownership; compilation and credential tests still pass.                                                            |
| Documentation       | README omits OCI sources; the debugger references a nonexistent build task. Check user command examples against CLI help and exercise local introductory workflows.                                  | Correct discrepancies, record executed examples separately from external-service examples.                                          |
| Continuing practice | Test-first guidance exists but does not explain when changing an old expectation is justified.                                                                                                       | Link one maintainer checklist from agent guidance covering test intent, coverage, platforms, performance, layout and documentation. |

## Results

The CLI builds on SDK 11.0.100 with zero Release warnings or errors. On Windows,
1,887 tests passed and 23 existing platform or privilege checks were skipped:

| Suite       | Passed | Skipped |
| ----------- | -----: | ------: |
| Unit        |  1,662 |       5 |
| Security    |     89 |      18 |
| Integration |    136 |       0 |

The malformed OCI tag and relative Linux cache override each had a failing
test before the fix. For `OciRepositoryTagMapper` specifically, unit-test line
coverage went from 88.57% to 94.29%, and branch coverage from 65.79% to 73.68%.
Malformed Git cache metadata now produces a miss; oversized replacements preserve
the previous tree. For `GitLinkCache`, Windows Debug unit-test line coverage went
from 65.85% to 68.90% and branch coverage from 53.33% to 67.19%.

Link and obsolete pack-target checksums use the same streaming helper. For a
64 MiB warm file (Windows Release, five reads per implementation), mean managed
allocation fell from 67,111,016 bytes to 393 bytes per digest; mean elapsed time
rose from 82 ms to 137 ms. Digests matched. The benefit is bounded memory.

Single-run Windows x64 native CLI timings, including process startup:
discovery in a new local project took 277 ms and repeat discovery 111 ms.
Installing a link selecting 500 files took 1,146 ms; strict audit took 194 ms.
Updating a pack that dropped a 16 MiB target took 268 ms; the obsolete file
was gone and its replacement existed. These are observations, not speedup claims.

Locked restore, strict Release build and Windows x64 native publish passed.
The updated NuGet graph reported no known vulnerabilities or deprecated packages
across the four projects, including transitive dependencies. CSharpier stays
at 1.3: upgrading it separately keeps unrelated formatting out of this change.

The documentation review compared 314 command-example lines with 82 CLI help
pages. Ten commands ran against a fresh local workspace: version, help, init,
local source registration, discovery, dry-run install, install, audit, outdated
and uninstall. Running the authoring tutorials exposed three guides that
registered catalogs outside the project. After correction, the first-pack,
new-version and release guides ran against local fixtures, including update and
strict audit. Examples requiring external services were not all exercised.

In the [first native CI run](https://github.com/lunarisdigitalsolutions/lunapack/actions/runs/47507047757),
Windows x64, Linux ARM64 and macOS ARM64 passed. Linux x64 integration and
macOS x64 unit testing hit the ten-minute suite timeout with no assertion
failures reported. See [PR 132](https://github.com/lunarisdigitalsolutions/lunapack/pull/132)
for subsequent runs. A later Linux x64 crash traced to a Spectre progress
thread writing to a closed redirected writer. Plain output now bypasses live
status; prompt input remains interactive where supported. The crash trace
does not establish the cause of the earlier timeouts.
