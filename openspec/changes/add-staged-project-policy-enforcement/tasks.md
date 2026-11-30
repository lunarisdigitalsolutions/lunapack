# Tasks

## 1. Define Policy State and Schema

- [x] 1.1 Add the version-1 project-policy model, defaults, YAML serialization
      registration, normalization, and current-state validation to the CLI;
      verify round-trip and no-policy compatibility through `ProjectStateStore`
      unit tests.
- [x] 1.2 Extend `projects/schema/lunapack.schema.json` for policy,
      typed source selectors, Git and script rules, and exact expiring waivers;
      verify valid and invalid fixtures with the schema and manifest-model test
      suites.
- [x] 1.3 Preserve an existing policy object and omitted defaults during
      unrelated configuration, source, install, and update persistence; verify
      with focused state-store and lifecycle persistence tests.
- [x] 1.4 Update `docs/developer/cli/configuration.md` and its reference page
      with the additive project-schema contract and compatibility behavior;
      verify examples parse and links resolve.

## 2. Implement Policy Evaluation

- [x] 2.1 Add normalized policy-source identities and exact selector matching
      using `SourceIdentityNormalizer`, including local, Git, and OCI paths;
      verify Windows separators, normalized URLs, renamed sources, and type-only
      selectors with unit tests.
- [x] 2.2 Implement allow/deny composition, immutable Git-ref checks, script-mode
      rules, deterministic finding codes, canonical subjects, and report/block
      result separation; verify deny precedence and report-versus-block parity.
- [x] 2.3 Implement exact UTC-expiring waivers, duplicate rule/subject
      validation, and one-finding-per-subject aggregation; verify boundary,
      expired, mismatched, and rule-specific waiver cases.
- [ ] 2.4 Add security-focused tests proving policy blocks cannot be bypassed by
      `--scripts run`, persisted source or pack trust, or interactive
      authorization; verify the policy boundary fails before trust evaluation.
- [x] 2.5 Create the next sequential accepted ADR and add it to
      `docs/internal/architecture/adr/index.md`, recording the project-owned
      policy boundary, trust precedence, compatibility risk, and source-selector
      decision; verify it follows the ADR template and links resolve.

## 3. Enforce Policy During Planning

- [ ] 3.1 Wire source policy ahead of configured source access for install,
      update, and link planning; verify a blocking rule prevents Git, OCI, or
      local source consumption and a report-only rule continues.
- [ ] 3.2 Evaluate final resolved pack, link, and external-source requirements
      before source-addition approval; verify transitive and proposed external
      sources cannot bypass policy and diagnostics are deduplicated.
- [ ] 3.3 Evaluate lifecycle script mode before `LifecycleHookAuthorizer` for
      install, update, and uninstall; verify allowed modes retain existing
      behavior while blocking findings prevent command resolution and
      confirmation.
- [ ] 3.4 Include active, waived, and report-only findings in normal and dry-run
      lifecycle output; verify dry runs remain mutation-free and blocking plans
      leave files and both state documents unchanged.
- [ ] 3.5 Update `docs/developer/cli/trust-and-scripts.md` and lifecycle command
      guidance to explain policy-versus-trust precedence, permitted modes,
      staging, and blocked cleanup paths; verify documented commands and examples.

## 4. Enforce Policy in Strict Audit

- [ ] 4.1 Build audit policy inputs from existing configured and lock
      provenance, including pack sources, link sources, and external-source
      fingerprints; verify no audit network access is attempted.
- [ ] 4.2 Render deterministic active and waived policy findings in strict audit;
      verify blocking findings return code `2`, report-only and fully waived
      findings preserve code `0`, and invalid policy returns code `1`.
- [ ] 4.3 Preserve `--fail-fast` managed-target scanning while reporting the
      complete policy result; verify CLI process tests cover policy findings plus
      missing or modified targets.
- [ ] 4.4 Update the public audit and strict-audit guidance with offline
      evaluation, waivers, exit codes, and the policy-aware CLI requirement;
      verify documented outcomes match process tests.

## 5. Complete Public and Internal Documentation

- [ ] 5.1 Add project-policy configuration, canonical selector and finding
      examples, waiver expiry behavior, report-to-block rollout, and downgrade
      limitations to the developer configuration reference; verify every example
      validates against `lunapack.schema.json`.
- [ ] 5.2 Update internal runtime and policy documentation with the evaluator
      boundary, planning order, strict-audit evidence, and non-goals; verify
      cross-links to the new ADR and related trust decisions.
- [ ] 5.3 Add the externally observable CLI policy feature to the Unreleased
      section of `projects/cli/CHANGELOG.md`; verify the entry is in the CLI
      changelog only and is retained in both package distributions.

## 6. Verify the Complete Change

- [ ] 6.1 Run `rtk openspec validate add-staged-project-policy-enforcement
--strict`; verify every artifact and delta is valid with no warnings.
- [ ] 6.2 Run `rtk dotnet build projects\cli\src\Lunapack.slnx`; verify the
      production and test projects compile.
- [ ] 6.3 Run `rtk dotnet test projects\cli\src\Lunapack.slnx`; verify policy
      unit, security, schema, integration, and process scenarios all pass.
- [ ] 6.4 Run the repository's Markdown/link validation for the changed docs
      and schema examples; verify no broken references or invalid examples remain.

## Workflow follow-up

- Apply this change only after the planning artifacts are reviewed.
- Archive the change after implementation, validation, and review are complete.
