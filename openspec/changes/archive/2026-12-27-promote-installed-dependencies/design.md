# Design

## Decision

Check for an installed dependency before resolving the graph of new packs.
Evaluate policy and resolve the exact release from its recorded source to
verify that users may request it directly. The validated lock already records
the selected dependency graph, targets, and file ownership. Add the requested
root to the project configuration and atomically replace that file alone.

Use the same preparation for preview and apply. Do not select a newer release
or rerun installation work. The lock does not record previous parameter
inputs, so promotion cannot establish that explicit input options would be
safe; reject them rather than ignoring them. Existing reachability rules
govern later uninstalls.
