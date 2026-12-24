# Composition and lifecycle

## Resolve one ordered graph

Composite packs assemble exact versions of other packs. Resolution selects one
version per pack ID, detects cycles and missing references, and records the
complete graph before files change. Two roots can share a dependency only when
they resolve it to the same exact version. A version conflict stops resolution
before files or project state change.

A pack is composite when its manifest has one or more `packs` references; a
pack with none is raw. `directInstallable` controls whether a release can be
selected as a requested install or update root and whether it appears in
discover or search. It does not limit dependency resolution: an installable
composite can reference a pack marked `directInstallable: false`. The full
catalog also remains available to `luna validate` and `luna inspect`.

A reference to a renamed pack resolves to the pack that replaces the same version.
Luna locks the new ID, so an older composite and a newer pack can share one
dependency under different IDs. See [Rename a pack](../how-to/rename-a-pack.md).

A shared dependency is one graph node. Luna resolves, locks, writes, and
processes its lifecycle hooks once per graph, not once per incoming reference.
Resolution visits requested roots in command or configuration order and walks
each manifest's `packs` list depth-first. Dependencies precede their consumers;
siblings retain declaration order; and a shared node keeps the position of its
first visit. This order also controls cross-pack hooks and managed-file merge
contributions. There is no separate consumer ordering override.

Parameter prompting and reference selection proceed together. Luna prompts a
pack's parameters in manifest order, evaluates its reference conditions, then
walks active references in manifest order. A false reference removes parameters
and descendants reachable only through that branch. A shared dependency remains
active when another selected path reaches it. The final active graph controls
source, file, hook, ownership, and lock planning. Candidate references still
resolve first so exact versions and graph-wide parameter contracts can be
validated.

## Resolve graph-wide parameters

Parameter names form one namespace across the graph. Every pack declaring the
same name receives the same resolved value; consumers cannot assign a different
value to each pack. Declarations must agree on type and on scalar versus
multi-select shape.

The declaration nearest an installed root wins as a complete declaration,
including requiredness, enum values, default, display name, and description.
These fields are not merged. A root declaration beats dependency declarations.
For equal-depth ties, later requested roots and later-resolved sibling
dependencies win. Reordering roots or references can therefore change the
winning declaration.

A composite can bind a literal or `${{ expression }}` value for a dependency.
Expressions read resolved parameters declared by the pack containing the
reference. A direct identifier preserves its typed value;
`iif(condition, whenTrue, whenFalse)` selects one compatible typed branch with
the shared condition grammar. Luna resolves expression dependencies before
prompting for the referenced transient parameter and rejects dependency cycles.

A binding is hidden from consumers unless a root declares that parameter. A
hidden binding is fixed across the graph: explicit `--parameter` input and
`--skip-variable` cannot override it. If several references bind the same
hidden name, the first binding encountered while evaluating roots from last to
first wins. Avoid competing bindings; they are not scoped to one dependency.

A composite reference can also remap managed targets for the referenced pack
and every dependency below it on that active graph path. The nearest matching
reference wins. Equivalent mappings from equal-depth diamond paths are valid;
different effective targets at that depth stop planning. Consumer command,
requested-pack, and top-level mappings override these pack-authored defaults.

For an exposed parameter, an explicit consumer value takes precedence over a
compatible project variable, then the winning declaration's default. Optional
unresolved strings and scalar enums render as empty strings, optional
multi-select enums render as empty arrays, and optional Booleans render as
false.

Parameter declarations are ordered. `requiredWhen` can make one parameter
required from an expression over parameters declared earlier in the same pack;
it cannot be combined with `required`. This ordering ensures every conditional
requiredness decision has resolved inputs before Luna decides whether to prompt.

## Apply files and lifecycle events

Install and update render selected templates, evaluate conditions, preflight
target actions, then write files and paired project state transactionally. A
dry run performs the same selection and preflight without changing files or
state. Updating recomputes the complete selected-root graph as one transaction.

If install or update fails after managed-file mutation begins, Luna attempts
every recorded rollback entry. When every managed-file restore succeeds, Luna
keeps the original operation error and exits non-zero without adding an
incomplete-rollback warning; any separate manifest or project-state restoration
failure remains visible in the output. If one or more managed-file restore
entries cannot be completed, Luna also prints
`Rollback incomplete; the project may be partially changed.` and lists each
unresolved project-relative path with its filesystem reason. Inspect every
listed path before retrying because Luna cannot claim that the project returned
to its pre-operation state. This diagnostic currently applies to pack install
and update managed-file rollback.

Lifecycle hooks add ordered work around that transaction. Each event can mix
executable scripts and non-executable instructions in manifest order. For an
installed node, `preInstall` runs before managed files and `postInstall` runs
after mutation. During update, each new node uses install hooks, each
version-changed node uses update hooks, and each unchanged node runs no hooks.
A dependency removed by an update does not run uninstall hooks. Explicit
uninstall uses `preUninstall` and `postUninstall` for removed nodes.

Events follow resolved graph order and preserve declaration order within each
pack. A composite reference can list `disabledHooks`; every incoming transient
reference contributes to the event-suppression union, while a pack installed
directly as a root keeps its own hooks enabled.

LunaPack authorizes every script before processing any hook, then launches
approved scripts with literal argv and no implicit shell. Instructions load
from the operation snapshot and display without script trust. LunaPack can
restore managed files and `lunapack.yml` after failure or instruction
cancellation, but it cannot roll back external process effects. Packed content
is copied into an operation snapshot and hashed before launch. Snapshot
roots cannot be links or reparse points. Unsupported child entries are omitted
with a warning while regular siblings remain available. Snapshot inspection is
not race-free against another process running as the same user.

Runtime hook conditions are evaluated during ordered dispatch. `scriptsSkipped()`
reflects whole-invocation script suppression. `previousScriptState()` observes
the nearest earlier script in the same pack and event, including static
`ignored` and authorization `skipped` outcomes. Potentially executable scripts
remain subject to up-front authorization before any instruction is displayed.

LunaPack checkpoints configuration and lock ownership after managed-file
mutation and before post hooks. A handled post-hook failure restores the prior
checkpoint and files; a hard interruption leaves ownership matching the applied
mutation. Uninstall uses exact locked releases for hooks and continues without
them, with a warning, when source content cannot be materialized.
