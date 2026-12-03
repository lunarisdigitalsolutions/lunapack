# Install the Luna CLI skill

The `luna-cli` agent skill lets a coding agent discover, compare, inspect,
preview, install, update, audit, author, and remove LunaPack packs. You describe
the outcome in the agent's conversation; the skill guides the agent through the
safe Luna CLI workflow.

The skill is guidance, not a second Luna executable. Install Luna first from
[Install LunaPack](installation.md) and make sure `luna --version` works in the
environment where the agent runs. The agent can then execute Luna for you
without requiring you to type the CLI commands manually.

If the executable is missing, the skill stops before pack operations and tells
you that only the guidance was installed. It offers a supported, exact-version
CLI installation route from [Install LunaPack](installation.md), but installing
or upgrading Luna, changing `PATH`, or altering global package state requires a
separate approval. After installation, verify `luna --version` and `luna --help`
in the agent's environment. If the installer changed your shell but the agent
cannot resolve `luna`, restart the shell or agent session rather than allowing
the skill to guess another binary or silently edit a profile. Without approval,
the skill supplies the manual installation link and leaves the project
unchanged.

## Prerequisites

- For the Skills CLI route, install Node.js 22.20.0 or newer. `skills@1.9.0`
  rejects older Node.js runtimes. Run `node --version` before installation.
- Run all commands from the consumer project, not from the LunaPack source
  checkout unless that source checkout is the intended consumer.
- Select the exact agent destination before installation and review the
  ownership preflight below.
- For the APM route, install APM 0.39.4 or newer and verify it with
  `apm --version`.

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
used by the documented Skills CLI, APM, and LunaPack routes. Add every other
agent-specific destination you select to `$targetPaths` before running it:

```powershell
$targetPaths = @(
  '.agents/skills/luna-cli',
  '.claude/skills/luna-cli'
)

$targetCollisions = @(
  foreach ($targetPath in $targetPaths) {
    $pathParts = @(
      $targetPath -split '[\\/]+' | Where-Object { $_ }
    )
    $candidatePath = '.'
    $reparseAncestor = $false

    foreach ($pathPart in $pathParts) {
      $candidatePath = Join-Path -Path $candidatePath -ChildPath $pathPart
      $candidateItem = Get-Item `
        -LiteralPath $candidatePath `
        -Force `
        -ErrorAction SilentlyContinue

      if (
        $null -ne $candidateItem -and
        ($candidateItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0
      ) {
        $reparseAncestor = $true
        break
      }
    }

    if ($reparseAncestor) {
      $targetPath
      continue
    }

    $targetItem = Get-Item `
      -LiteralPath $targetPath `
      -Force `
      -ErrorAction SilentlyContinue

    if ($null -eq $targetItem) {
      continue
    }

    if (
      -not $targetItem.PSIsContainer -or
      @(Get-ChildItem -LiteralPath $targetPath -Force -Recurse).Count -gt 0
    ) {
      $targetPath
    }
  }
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

The preflight stops on files, links at the target or any existing ancestor,
nonempty directories, or a matching lock/configuration entry. An empty, ordinary
directory is available for reuse; LunaPack uninstall can leave that directory
behind. Add other agent destinations to `$targetPaths`, then rerun the preflight
before installation. Do not bypass a collision with `--force`, `--rename`, or a
manual copy.

## Install with the Skills CLI

The root `skills.sh.json` exposes the canonical LunaPack release without copying
its files to another source location. Install the whole repository and select
only `luna-cli`:

```powershell
npx --yes skills@1.9.0 add `
  lunarisdigitalsolutions/lunapack@0bd590910e6e66f3eb45f02d0a7d55458cbd11ef `
  --skill luna-cli `
  --copy
```

Run this command from the consumer project. It intentionally does not pass the
installer's `--yes` option: select only the agents intended for the project and
review the destination before confirming. In automation, require explicit
`--agent` IDs and preflight each destination before adding `--yes`.

### Claude Code

Claude Code uses `.claude/skills`, so select the target explicitly:

```powershell
npx --yes skills@1.9.0 add `
  lunarisdigitalsolutions/lunapack@0bd590910e6e66f3eb45f02d0a7d55458cbd11ef `
  --skill luna-cli `
  --agent claude-code `
  --copy `
  --yes
```

Skills CLI 1.9.0 installs that copy at `.claude/skills/luna-cli/SKILL.md`.
Universal targets such as OpenCode install under `.agents/skills/luna-cli`.

Verify the deployed skill and inspect the installer record separately:

```powershell
npx --yes skills@1.9.0 list --json
Get-Content -LiteralPath skills-lock.json -Raw
Test-Path .claude/skills/luna-cli/SKILL.md
Test-Path .agents/skills/luna-cli/SKILL.md
```

Only the selected agent's path should return `True`. In Skills CLI 1.9.0,
`list --json` confirms the deployed path and source type, but it does not include
the resolved commit. Inspect `skills-lock.json` and assert that the `luna-cli`
entry records the reviewed source, `ref`, `commit`, canonical `skillPath`, and
`computedHash` before committing it. Older installations can have
`.agents/skills-lock.json`; retain that file until the original installer has
removed its record. Do not migrate ownership by editing either lock by hand.

For audited automation, install the exact CLI package as a development
dependency instead of downloading a transient `npx` package on every run. Commit
`package.json` and `package-lock.json`, restore them with `npm ci`, and invoke the
local binary with an explicit agent:

```powershell
npm install --save-dev --save-exact skills@1.9.0
npm exec -- skills add `
  lunarisdigitalsolutions/lunapack@0bd590910e6e66f3eb45f02d0a7d55458cbd11ef `
  --skill luna-cli `
  --agent claude-code `
  --copy `
  --yes
```

Run the ownership preflight before that install, review the resulting
`package-lock.json` and `skills-lock.json`, and keep both exact source revisions
when no reviewed update has been approved.

## Install with Microsoft APM

APM addresses the concrete skill directory, because the repository's
`skills.sh.json` is a Skills CLI discovery manifest. Use a direct Git virtual
path and select the intended harness explicitly:

```powershell
apm install `
  "lunarisdigitalsolutions/lunapack/projects/packs/lunapack/guidance/luna-cli/1.0.0/targets/.agents/skills/luna-cli#0bd590910e6e66f3eb45f02d0a7d55458cbd11ef" `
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

The `#` suffix is an exact reviewed 40-character commit, so APM cannot silently
move the source during a later resolution. The generated `apm.lock.yaml` still
records the resolved commit and deployment hashes. Commit and review both
`apm.yml` and `apm.lock.yaml` after the install.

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
  --ref 0bd590910e6e66f3eb45f02d0a7d55458cbd11ef `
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

Inspect the relevant generated project state after removal. If a nonempty
target, link, or ownership record remains, investigate it before running another
installer. An empty, ordinary directory may remain after LunaPack uninstall and
is accepted by the preflight once all ownership records are gone.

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
