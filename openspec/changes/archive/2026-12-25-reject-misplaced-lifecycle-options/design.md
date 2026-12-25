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

### Reject only declared options as values

A destination may start with `-`, so other values of that form stay valid. A
directory with the exact name of an option is still reachable as `./--dry-run`.

### Check links in the handler

Whether a reference names a link depends on project configuration, so the handler
checks pack-only options for all references before it processes the first one.

## Risks / Trade-offs

- **A value equal to an option name was accepted before:** It is listed in the
  changelog together with the `./` form.
