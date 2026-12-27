---
status: accepted
date: 2026-12-27
decision-makers:
  - Lunaris Engineering
---

# ADR-0128: Keep Agent Rules in AGENTS.md and Ship No Tool Server

## Context and Problem Statement

The `agent` family gets its first packs: `agent-instructions` for the
instruction files that coding agents read, and `agent-mcp-config` for the
list of Model Context Protocol servers of a repository. Several tools read
several files, and later packs will add rules for one technology and
perhaps a server. Two questions needed one answer for these and for later
packs: in which file a pack writes a rule for agents, and whether a pack
may bring a server that starts on the computer of a developer.

## Decision Drivers

- A rule that is written twice drifts apart.
- Claude Code reads `AGENTS.md` only when no `CLAUDE.md` or
  `CLAUDE.local.md` exists, and several GitHub Copilot features read only
  `.github/copilot-instructions.md`.
- Packs add sections to `AGENTS.md` in any install order, and existing
  content stays.
- A tool server runs code with the rights of the developer who starts it.
- A plain install works without a question and without a parameter.

## Considered Options

For the rules:

- The same rules in each file that a tool reads.
- Rules in `AGENTS.md`, and only an import or a pointer in the other files.
- `AGENTS.md` alone, without a file for a single tool.

For the server list:

- A file with one or two well-known servers as examples.
- A file with an empty list, and examples on the pack page.

## Decision Outcome

Chosen option for the rules: "Rules in `AGENTS.md`, and only an import or a
pointer in the other files", because it is the only option that keeps one
source and still reaches a tool that does not read `AGENTS.md`.

- A pack writes a rule for agents into `AGENTS.md`, as a marked section of
  its own. No pack writes a rule into `CLAUDE.md` or
  `.github/copilot-instructions.md`.
- `agent-instructions` owns the sections with the import and the pointer.
  Each of the two tool files is a parameter, on by default.
- `agent-instructions` adds a title to `AGENTS.md` only when it gets the
  parameter `title`, as `repository-readme` does for `README.md`. A plain
  install adds none, so a file that has a title never gets a second one.
- A pack adds to `AGENTS.md`, `.mcp.json`, and `.vscode/mcp.json` with a
  merge, never with a copy.
- A section names a command only when the pack depends on the pack that
  installs it. `agent-instructions` names the root task scripts with
  `rootTasks=true` and then depends on `repository-tasks`.

Chosen option for the server list: "A file with an empty list, and examples
on the pack page", because an install must not start code of a third party.

- `agent-mcp-config` merges only the root key with an empty object, with the
  JSON merge. An existing file keeps its servers.
- `.mcp.json` is the default file, because Claude Code, Copilot in Visual
  Studio Code, and Copilot CLI read it. `.vscode/mcp.json` is a choice.
- A later pack that adds a server names an exact version, puts no secret
  into the file, and says on its page what the server can reach.

### Consequences

- Good, because a rule has one place, whatever tools a team uses.
- Good, because an install of the two packs runs nothing and downloads
  nothing.
- Bad, because the Copilot pointer is a sentence and not an import. A
  feature that cannot open a file gets no rule.
- Bad, because `agent-mcp-config` alone gives a team an empty file and a
  page. The value comes with the first server that a person adds.
- Bad, because Luna does not remove merged JSON, so the files stay after an
  uninstall.

### Confirmation

`scripts/packs/tests/agent-basics.test.mjs` checks every release under
`projects/packs`: a managed file with the target `AGENTS.md`, `.mcp.json`,
or `.vscode/mcp.json` uses a merge, and no pack other than
`agent-instructions` has the target `CLAUDE.md` or
`.github/copilot-instructions.md`. It also checks that the tool files add
only the import and the pointer and repeat no line of `AGENTS.md`, that the
installed server lists are empty, and that existing servers stay. See
[Maintained pack checks](../../development/pack-checks.md#coding-agent-test).

## Pros and Cons of the Options

### The same rules in each file

- Good, because every tool gets every rule.
- Bad, because three files must change for one rule, and they drift apart.

### `AGENTS.md` alone

- Good, because it is the smallest install.
- Bad, because an existing or personal `CLAUDE.md` turns `AGENTS.md` off in
  Claude Code, and nobody sees it.
- Bad, because several Copilot features get no instruction at all.

### A file with example servers

- Good, because the file shows the format.
- Bad, because the install then brings code of a third party, and an entry
  without an exact version runs whatever is newest.
- Bad, because the pack cannot check a version that it pins.

## More Information

The facts about the tools were checked against the vendor documentation on
25 and 27 December 2026. The pack pages name the sources. Look at this decision
again when GitHub Copilot reads `AGENTS.md` in every feature, or when
Claude Code reads it next to a `CLAUDE.md` by default: the matching
parameter then gets the default `false` in a new version of the pack.
