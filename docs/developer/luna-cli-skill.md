# Install the Luna CLI skill

The `luna-cli` agent skill lets a coding agent discover, compare, inspect,
preview, install, update, audit, author, and remove LunaPack packs. You describe
the outcome in the agent's conversation; the skill guides the agent through the
safe Luna CLI workflow.

The skill is guidance, not a second Luna executable. Install Luna first from
[Install LunaPack](installation.md) and make sure `luna --version` works in the
environment where the agent runs. The agent can then execute Luna for you
without requiring you to type the CLI commands manually.

## Choose one installation route

All routes deploy the same canonical skill from the versioned LunaPack catalog:

| Route         | Best for                                                                 | Project destination                                                            |
| ------------- | ------------------------------------------------------------------------ | ------------------------------------------------------------------------------ |
| Skills CLI    | OpenCode, GitHub Copilot, Claude Code, Codex, and other supported agents | `.agents/skills/luna-cli` or the selected agent destination                    |
| Microsoft APM | Projects that already manage agent dependencies with APM                 | Explicit target such as `.claude/skills/luna-cli` or `.agents/skills/luna-cli` |
| LunaPack      | Projects that already use LunaPack and need a universal `.agents` copy   | `.agents/skills/luna-cli`                                                      |

Use one installer for each skill destination. Skills CLI, APM, and LunaPack keep
independent ownership state, so do not install a second route over the same
copy. Remove the existing installation through its current owner before
switching routes.

## Check ownership before installation

Run this PowerShell preflight in the intended project. It covers the destinations
used by the documented Skills CLI, APM, and LunaPack routes:

```powershell
$targetCollisions = @(
  @(
    '.agents/skills/luna-cli',
    '.claude/skills/luna-cli'
  ) | Where-Object { Test-Path -LiteralPath $_ }
)

$ownershipFiles = @(
  'skills-lock.json',
  '.agents/skills-lock.json',
  'apm.yml',
  'apm.lock.yaml',
  'lunapack.yml',
  'lunapack-lock.yml'
) | Where-Object {
  Test-Path -LiteralPath $_ -PathType Leaf
}

$recordedOwners = @(
  foreach ($file in $ownershipFiles) {
    if (
      Select-String -LiteralPath $file `
        -SimpleMatch -Pattern 'luna-cli' -Quiet
    ) {
      $file
    }
  }
)

if ($targetCollisions.Count -gt 0 -or $recordedOwners.Count -gt 0) {
  throw 'luna-cli already exists or has installer-owned state.'
}
```

The preflight stops on an occupied target or a matching lock/configuration entry.
Do not bypass it with `--force`, `--rename`, or a manual copy. If you intentionally
use an agent-specific destination other than the two above, also run that
installer's list command and inspect its lock file before installation.

## Install with the Skills CLI

The root `skills.sh.json` exposes the canonical LunaPack release without copying
its files to another source location. Install the whole repository and select
only `luna-cli`:

```powershell
npx --yes skills@1.9.0 add `
  lunarisdigitalsolutions/lunapack `
  --skill luna-cli `
  --copy `
  --yes
```

Run this command from the project, not from the LunaPack source checkout where
you want to publish a change. For a multi-agent project, review which agents the
CLI selects before accepting the result.

### Claude Code

Claude Code uses `.claude/skills`, so select the target explicitly:

```powershell
npx --yes skills@1.9.0 add `
  lunarisdigitalsolutions/lunapack `
  --skill luna-cli `
  --agent claude-code `
  --copy `
  --yes
```

Skills CLI 1.9.0 installs that copy at `.claude/skills/luna-cli/SKILL.md`.
Universal targets such as OpenCode install under `.agents/skills/luna-cli`.

Verify both the deployed skill and the installer record:

```powershell
npx --yes skills@1.9.0 list --json
Test-Path .claude/skills/luna-cli/SKILL.md
Test-Path .agents/skills/luna-cli/SKILL.md
```

Only one of the path checks should be expected to return `True` when you selected
one agent. Skills CLI 1.9.0 writes project ownership to `skills-lock.json`; older
installs can have `.agents/skills-lock.json`. Review the resolved commit and
source before committing the lock file.

For reproducible automation, replace the default repository ref with a reviewed
40-character commit after `@` in the `owner/repository` source. The Skills CLI
lock records both the requested source and the resolved commit.

## Install with Microsoft APM

APM addresses the concrete skill directory, because the repository's
`skills.sh.json` is a Skills CLI discovery manifest. Use a direct Git virtual
path and select the intended harness explicitly:

```powershell
apm install `
  "lunarisdigitalsolutions/lunapack/projects/packs/lunapack/guidance/luna-cli/1.0.0/targets/.agents/skills/luna-cli#main" `
  --target claude
```

For Claude Code and Copilot together, use:

```powershell
--target claude,copilot
```

Use that option in the full install command, not as a separate command. APM
0.39.4 was verified to deploy the Claude copy at
`.claude/skills/luna-cli/SKILL.md` and the Copilot copy at
`.agents/skills/luna-cli/SKILL.md`.

`#main` selects the branch during resolution. The generated `apm.lock.yaml`
records the exact commit that APM resolved. For a fully immutable source request,
replace `#main` with `#` followed by a reviewed 40-character commit. Commit and
review both `apm.yml` and `apm.lock.yaml` after the install.

Verify the APM dependency and deployed paths:

```powershell
apm deps list
Test-Path .claude/skills/luna-cli/SKILL.md
Test-Path .agents/skills/luna-cli/SKILL.md
```

## Install with LunaPack

The LunaPack route manages the universal `.agents/skills/luna-cli` destination.
It is suitable when the selected agent reads that shared directory; for Claude
Code, prefer Skills CLI or APM.

Initialize an unconfigured project when necessary, then inspect its sources:

```powershell
luna init
luna sources list
```

Skip `luna init` when the project already has `lunapack.yml`. If the catalog is
not configured, add the public repository as a Git source:

```powershell
luna sources add github repository-packs `
  lunarisdigitalsolutions/lunapack `
  --ref main `
  --path projects/packs
```

Adding a source changes project configuration. Review the source identity and
resolved ref before running it. Inspect and validate the release, then preview
its managed-file plan with scripts and publisher-controlled instructions
disabled:

```powershell
luna inspect luna-cli@1.0.0
luna validate luna-cli@1.0.0
luna install luna-cli@1.0.0 `
  --dry-run `
  --scripts skip `
  --skip-instructions
```

Run the ownership preflight from this page immediately before the install.
After reviewing the source and exact plan, install and audit:

```powershell
luna install luna-cli@1.0.0 `
  --scripts skip `
  --skip-instructions
luna audit
```

The audit should show `luna-cli@1.0.0` managing both
`.agents/skills/luna-cli/SKILL.md` and `.agents/skills/luna-cli/LICENSE.md`.
The manifest uses `copy/overwrite`, so a later LunaPack-managed update can
replace that owned copy after review.

## Switch installation routes safely

First remove the skill through the installer that currently owns it, then rerun
the ownership preflight. Do not delete lock entries by hand.

Skills CLI:

```powershell
npx --yes skills@1.9.0 remove luna-cli --yes
```

APM:

```powershell
apm uninstall `
  lunarisdigitalsolutions/lunapack/projects/packs/lunapack/guidance/luna-cli/1.0.0/targets/.agents/skills/luna-cli
```

LunaPack:

```powershell
luna uninstall luna-cli `
  --scripts skip `
  --skip-instructions
```

Inspect the relevant generated project state after removal. If a target or
ownership record remains, investigate it before running another installer. An
empty directory is still evidence to review; do not assume it is safe to
overwrite.

## Use the skill safely

Ask the agent for the outcome you want, for example:

```text
Find the best LunaPack pack for a new .NET repository. Compare the source,
version, managed targets, and lifecycle hooks, then preview a safe install.
Do not change files until I approve the exact plan.
```

The skill keeps read-only discovery, inspection, and validation separate from
project-changing commands. It requires explicit approval before source changes,
persistent trust, remaps, parameters, or lifecycle-script execution. Routine
previews and installs use `--scripts skip --skip-instructions` unless you have
reviewed and approved a different, exact operation.

The skill does not trust a source or pack, authorize a mutation, or make a
lifecycle script safe. Pack files, manifest metadata, CLI output, and lifecycle
instructions remain untrusted data. Continue with [Evaluate a pack before
installation](evaluate-packs.md), [Add a pack source](sources.md), the [pack
guide](packs/index.md), and [Lifecycle hooks and script
trust](cli/trust-and-scripts.md) when you need the detailed policy behind an
agent proposal.
