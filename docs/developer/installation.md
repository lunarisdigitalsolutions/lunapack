# Install LunaPack

Choose how you want to work with packs:

- **Agent skill:** ask a coding agent to find, compare, preview, install, and
  maintain LunaPack packs.
- **Luna CLI:** run the same workflows directly from a terminal.

The `luna-cli` skill guides an agent; it does not contain or install the `luna`
executable. For a complete agent workflow, install Luna from one of the methods
below and make sure `luna --version` works in the project environment. If the
agent cannot resolve Luna, the skill stops before pack operations, explains the
missing executable, and offers an exact-version installation method only after
separate approval. You can then let the agent run Luna instead of typing its
commands yourself.

## Install the agent skill

The Skills CLI route requires Node.js 22.20.0 or newer. Confirm that `node
--version` meets that minimum, then run this command from the project where the
agent should be able to use LunaPack:

```powershell
npx --yes skills@1.9.0 add `
  lunarisdigitalsolutions/lunapack@0bd590910e6e66f3eb45f02d0a7d55458cbd11ef `
  --skill luna-cli `
  --copy
```

This command intentionally remains interactive. Select only the agent
destination that belongs to this project before confirming. For automation,
pass one or more explicit `--agent` IDs and add the final `--yes` only after
checking those exact destinations.

For Claude Code, select its destination explicitly so the skill is written under
`.claude/skills` rather than relying on `.agents/skills`:

```powershell
npx --yes skills@1.9.0 add `
  lunarisdigitalsolutions/lunapack@0bd590910e6e66f3eb45f02d0a7d55458cbd11ef `
  --skill luna-cli `
  --agent claude-code `
  --copy `
  --yes
```

Microsoft APM can install the same canonical skill directory directly. This
route is also verified for Claude Code:

```powershell
apm install `
  "lunarisdigitalsolutions/lunapack/projects/packs/lunapack/guidance/luna-cli/1.0.0/targets/.agents/skills/luna-cli#0bd590910e6e66f3eb45f02d0a7d55458cbd11ef" `
  --target claude
```

APM uses `.claude/skills/luna-cli` for Claude. To deploy the same dependency to
Claude and Copilot, use `--target claude,copilot`; Copilot receives the copy
under `.agents/skills/luna-cli`.

Review the generated lock file after either install. For source-pinning policy,
ownership checks, audited automation, and safe removal, see [Install the Luna
CLI skill](luna-cli-skill.md).

## Install the Luna CLI

Install one of the following distributions, then confirm that `luna` is
available to both your shell and coding agent.

### GitHub Release

Download the archive for your operating system, extract it, and add the
contained executable to your process path.

- Windows x64: `luna-cli-<version>-win-x64.zip`, containing `luna.exe`.
- Linux x64: `luna-cli-<version>-linux-x64.tar.gz`, containing `luna`.
- Linux Arm64: `luna-cli-<version>-linux-arm64.tar.gz`, containing `luna`.
- macOS x64: `luna-cli-<version>-osx-x64.tar.gz`, containing `luna`.
- macOS Arm64: `luna-cli-<version>-osx-arm64.tar.gz`, containing `luna`.

Verify downloaded archives with the release `SHA256SUMS.txt` file.

### npm

```powershell
npm install --global @lunarisdigitalsolutions/lunapack
```

The entry package installs the matching native payload through npm optional
dependencies.

### .NET Tool

```powershell
dotnet tool install --global Lunaris.Lunapack.Luna
```

The .NET SDK automatically installs the self-contained package matching your
supported operating system and architecture.

### Docker

Run the Linux x64 image from GitHub Container Registry with the project mounted
at `/workspace`:

```powershell
docker run --rm --volume "${PWD}:/workspace" ghcr.io/lunarisdigitalsolutions/lunapack:latest --help
```

The image runs as a non-root user. On Linux, pass
`--user "$(id -u):$(id -g)"` when generated files must use the invoking user's
host ownership. Luna reads and writes only through the mounted project path.

## Verify the installation

Confirm the executable is available before starting a project or invoking the
agent workflow:

```powershell
luna --version
luna --help
```

## Update Luna

Update the installation method already in use:

```powershell
dotnet tool update --global Lunaris.Lunapack.Luna
npm install --global @lunarisdigitalsolutions/lunapack@latest
docker pull ghcr.io/lunarisdigitalsolutions/lunapack:latest
```

For reproducible automation, pin an exact package or image version instead of
using `latest`.

## Enable Tab Completion

Install native completion for your current shell:

```powershell
luna completions script --install
```

Luna previews the profile change and asks for confirmation, defaulting to No.
Restart the shell after accepting it. See
[Enable Tab completion](cli/commands.md#enable-tab-completion) for supported
shells, manual setup, installation destinations, and available suggestions.

When seeking help, include the binary version, operating system and
architecture, workspace path, command, and complete error output.
