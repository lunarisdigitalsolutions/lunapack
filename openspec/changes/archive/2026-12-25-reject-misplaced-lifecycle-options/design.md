# Design

## Context

System.CommandLine assigns unknown options to an argument without an upper limit,
and gives an option that needs a value the next token even when that token is an
option. The handlers process references one after another.

## Goals / Non-Goals

**Goals:**

- A command line that is wrong as written changes nothing.
- New options are covered without extra code.

**Non-Goals:**

- Preview an uninstall or a link operation.
- Roll back earlier references when a later valid reference fails.

## Decisions

### Validate while parsing

Parse errors stop a command before its handler runs. The option check reads the
options of the command and the recursive options of its parents, so it also
covers options added later.

### Reuse the pack-ID rule

Pack manifests and link definitions already require pack-ID syntax, and versions
are compared as NuGet versions. A reference outside this syntax can never
succeed, so rejecting it early removes no working command.

### Reject values that start with a dash where none is valid

Parameter names, variable names, and script modes never start with a dash. A
directory can, but a mistyped option is far more likely, and the directory is
still reachable as `./--dry-run`. A remapping source may be a path that starts
with a dash, so remapping options reject only options of the command.

### Check links in the handler

Whether a reference names a link depends on project configuration, so the handler
checks pack-only options for all references before it processes the first one.
Links ignore other pack input. Rules about combining or resolving that input
apply only when a pack is requested, so link commands that worked before still
work.

## Risks / Trade-offs

- **A destination that starts with a dash was accepted before:** It is listed in
  the changelog together with the `./` form.
