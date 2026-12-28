# Pack lifecycle implementation boundaries

The lifecycle service coordinates each operation. Planning and preparation
resolve changes, construct managed-file and hook plans, and project resulting
state; hook preparation and dispatch handle authorization and execution.
Managed-file execution applies updates or removals, compensation attempts to
restore snapshots after failure, and the reporter presents diagnostics. These
are internal boundaries: the refactor does not change the CLI, lock-file, or
JSON contracts.

A dry run describes a plan made from the state observed by that invocation.
An actual invocation plans again; it does not apply a saved preview. Execution
also performs selected checks, including path safety at removal time, but this
is not a guarantee that every planned file's content is revalidated immediately
before mutation. In particular, uninstall reads and snapshots a target at
removal time and may remove it even if it changed after planning.

After managed-file mutation, state is checkpointed before post-mutation hooks,
then saved again after those hooks succeed. On a handled failure, compensation
attempts to restore prior state, the manifest, and managed-file snapshots.
Restoration itself can fail, and a hard interruption need not run compensation.
Snapshots do not cover arbitrary hook effects, including other files or external
systems; those effects are not generally reversible. See
[ADR-0055](../architecture/adr/0055-extend-recoverable-lifecycle-hooks-through-uninstall.md).
