# Install the Luna CLI skill

The `luna-cli` skill lets a coding agent find, evaluate, and preview LunaPack
packs before changing project files. It is guidance for the `luna` executable,
not a replacement for it. [Install Luna first](installation.md) and confirm
that `luna --version` works in the environment where the agent runs.

## Install with Skills CLI

From the project where the agent should use LunaPack:

```powershell
npx --yes skills add lunarisdigitalsolutions/lunapack --skill luna-cli --copy
```

The installer lets you select the intended agent. For Claude Code, target its
skill directory explicitly:

```powershell
npx --yes skills add lunarisdigitalsolutions/lunapack --skill luna-cli --agent claude-code --copy --yes
```

## Install with Microsoft APM

```powershell
apm install lunarisdigitalsolutions/lunapack --target claude
```

APM reads the repository's root package and installs the canonical Luna CLI
skill. To deploy it to Claude and a universal agent target such as Copilot, use
`--target claude,copilot`.

Claude Code uses `.claude/skills/luna-cli`. OpenCode, GitHub Copilot, and other
universal agent targets use `.agents/skills/luna-cli`. Use one installer per
destination, and remove an existing installation with the same installer before
switching routes.

## If Luna is not installed

Installing the skill does not install the CLI. When `luna --version` cannot
run, the skill stops before pack operations and explains that the executable is
missing. It may offer [the Luna installation options](installation.md), but it
will not install or upgrade Luna, change `PATH`, or alter global package state
without separate approval. Once Luna is available, verify it from the agent's
environment before continuing:

```powershell
luna --version
luna --help
```

## Use the skill safely

Ask for an outcome rather than individual commands. For example:

> Find a maintained pack for a standard .NET project. Inspect its source,
> managed files, and version; then run a dry run with lifecycle scripts skipped.
> Do not change project files until I approve the exact plan.

The skill keeps discovery and inspection read-only, uses exact pack versions for
the reviewed operation, and adds `--scripts skip --skip-instructions` when
previewing or applying routine changes. A dry run is a proposal, not approval for
a later mutation.
