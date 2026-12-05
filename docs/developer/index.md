# What is LunaPack?

LunaPack is a manifest format and CLI for reusable, versioned engineering
packs. Its `luna` CLI applies and maintains selected files without copying an
entire repository and losing ownership history. A coding agent can drive the
same reviewed workflow through the `luna-cli` skill, so you can discover and
maintain packs in conversation instead of typing every command.

## What you can do

- Start a project with a pack from a local folder, Git repository, or OCI registry.
- Ask a coding agent to find, compare, and evaluate the right pack.
- Preview installation before files or project state change.
- Check available updates and apply them deliberately.
- Get selected files from Git without a pack.
- Create a pack once and make it available to other projects.

## Get started

1. [Install Luna and choose an interface](installation.md): use the CLI
   directly, install the agent skill, or do both.
2. [Add a pack source](sources.md).
3. [Evaluate a pack](evaluate-packs.md) before changing project files.
4. [Discover and install a pack](install-packs.md).
5. [Update packs](update-packs.md) when a newer release is available.

For agent-first setup, including Claude Code and Microsoft APM destinations, use
[Install the Luna CLI skill](luna-cli-skill.md).

```text
pack.yml -> agent or shell -> luna -> reviewed project files
```

A pack defines reusable content. The agent skill can guide discovery and
review; Luna resolves and applies the approved plan. The project records its
requested packs and resolved state so the next change is clear.

## Choose a guide

- Everyday work covers [updates](update-packs.md),
  [parameters and variables](parameters-and-variables.md),
  [target remapping](remap-targets.md), and
  [lifecycle hooks](lifecycle-hooks.md).
- Advanced workflows cover [Luna Links](manage-links.md),
  [external-source approval](advanced/approve-external-sources.md),
  [Git source behavior](advanced/git-source-behavior.md),
  [existing-file adoption](advanced/adopt-existing-files.md), and
  [audit and recovery](advanced/audit-and-recover.md).
- [CLI reference](cli/index.md) for the supported command surface and project
  documents.
- [Pack guide](packs/index.md) to create, release, and understand packs.
- [Automation guide](automation.md) for noninteractive validation and installs.
- [Troubleshooting](troubleshooting.md) for common failures and recovery.
- [Usage threat model](threat-model.md) for pack, source, workspace, and lifecycle
  security boundaries.
