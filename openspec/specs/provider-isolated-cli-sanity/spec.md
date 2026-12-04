# provider-isolated-cli-sanity Specification

## Purpose

Independently verify Git and OCI CLI catalog, lifecycle, cache, and timing
behavior with attributable results and isolated provider fixtures.

## Requirements

### Requirement: Exercise Git and OCI sanity phases independently

The CLI sanity workflow SHALL run Git and OCI provider phases in separate
workspaces and SHALL keep their configured source lists independent. The Git
phase SHALL finish with no Git source available in the OCI phase, and the OCI
phase SHALL not use Git as a fallback source. Each phase SHALL run catalog and
pack lifecycle checks sufficient to identify provider-specific failures.

#### Scenario: Switch from Git to OCI

- **WHEN** the sanity script completes Git lifecycle checks
- **THEN** it removes or isolates the Git source configuration before adding the
  OCI source and begins the OCI phase in a separate workspace

#### Scenario: Detect an OCI-only failure

- **WHEN** Git succeeds but the local OCI source cannot publish, discover, or
  install the test pack
- **THEN** the sanity run fails and attributes the failure to the OCI phase
  without reporting Git as the source of the pack

### Requirement: Publish a pack to a local HTTPS OCI registry

The OCI sanity phase SHALL start an OCI Distribution-compatible local registry,
protect it with HTTPS, and trust only the generated test certificate for the
sanity process. It SHALL publish the existing sanity pack with `luna publish`,
verify the resulting repository and immutable manifest digest, and then use that
local source for the OCI provider phase. The normal Luna OCI client SHALL be
used; production TLS verification SHALL NOT be disabled.

#### Scenario: Round-trip local OCI publication

- **WHEN** sanity publishes the configured test pack to the local registry
- **THEN** OCI catalog commands discover the resulting release and lifecycle
  commands consume content matching the returned manifest digest

#### Scenario: Clean up the registry fixture

- **WHEN** publication, any OCI command, or timing assertion fails
- **THEN** sanity stops the local registry and removes fixture data and temporary
  trust material

### Requirement: Label sanity timings by provider and cache state

Every timed sanity record SHALL identify provider (`Git` or `OCI`), command,
phase or tier, and cache state (`miss`, `hit`, `network`, or `not-applicable`).
The GitHub job summary and console report SHALL provide separate Git and OCI
tables and totals. A mixed aggregate MAY be shown only in addition to those
provider totals.

#### Scenario: Attribute a slow lifecycle command

- **WHEN** OCI `install` exceeds its budget while Git `install` is within budget
- **THEN** the report and failure identify `OCI install`, its cache state, and the
  OCI budget without a combined-provider ambiguity

#### Scenario: Distinguish publish setup from consumer operations

- **WHEN** the OCI phase publishes its test pack
- **THEN** publish appears as an OCI network/setup timing record and is not
  included as an OCI cache-hit consumer operation

### Requirement: Gate each provider with calibrated budgets

Sanity SHALL accept separate enabled/disabled budget controls for at least Git
cache-hit, Git network or cache-miss, OCI cache-hit, and OCI network or
cache-miss operations. A budget of zero SHALL disable only that corresponding
gate. Overruns SHALL fail the phase after the timing report is written and SHALL
name the provider, command, cache state, observed duration, and budget.

#### Scenario: Fail an OCI cache regression

- **WHEN** an OCI content-cache hit takes longer than its configured budget
- **THEN** sanity writes the timing report and exits non-zero with OCI cache-hit
  context

#### Scenario: Keep Git misses independent

- **WHEN** the Git cache-miss budget is disabled but another budget remains on
- **THEN** Git miss operations are reported without being asserted while all other
  enabled provider budgets remain enforced

### Requirement: Cover catalog and lifecycle commands in both provider phases

Each provider phase SHALL execute `discover`, `search`, `validate`, `inspect`,
`install`, `audit`, `outdated`, `update`, and `uninstall` against only its own
source. Discovery SHALL include an initial cache-population measurement and a
subsequent cache-hit measurement. Lifecycle measurements SHALL identify whether
materialized content was restored from the immutable pack-content cache or came
from the miss path.

#### Scenario: Measure both discovery states

- **WHEN** sanity runs provider discovery
- **THEN** the initial populated-catalog state and subsequent unchanged catalog
  state are recorded separately

#### Scenario: Exercise provider installation and removal

- **WHEN** a provider phase succeeds
- **THEN** it installs, audits, evaluates updates, uninstalls, and audits again
  while the provider source remains isolated from the other provider
