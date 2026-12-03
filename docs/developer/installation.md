# Install LunaPack

LunaPack versions reusable project setup—such as CI, tooling, documentation,
and team standards—in packs that can be reviewed and updated. Install the
`luna` executable first to use those packs from a terminal or a coding agent.

## Install the Luna CLI

Choose the distribution that fits your environment.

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

The .NET SDK installs the self-contained package matching your operating system
and architecture.

### GitHub Release

Download the archive for your operating system from the
[latest release](https://github.com/lunarisdigitalsolutions/lunapack/releases/latest),
extract it, and add the contained executable to your process path.

- Windows x64: `luna-cli-<version>-win-x64.zip`
- Linux x64: `luna-cli-<version>-linux-x64.tar.gz`
- Linux Arm64: `luna-cli-<version>-linux-arm64.tar.gz`
- macOS x64: `luna-cli-<version>-osx-x64.tar.gz`
- macOS Arm64: `luna-cli-<version>-osx-arm64.tar.gz`

Verify downloaded archives with the release `SHA256SUMS.txt` file.

### Docker

Run the Linux x64 image from GitHub Container Registry with the project mounted
at `/workspace`:

```powershell
docker run --rm --volume "${PWD}:/workspace" ghcr.io/lunarisdigitalsolutions/lunapack:latest --help
```

The image runs as a non-root user. On Linux, pass
`--user "$(id -u):$(id -g)"` when generated files must use the invoking user's
host ownership.

## Verify the installation

```powershell
luna --version
luna --help
```

## Update Luna

Use the update method for the installation you chose:

```powershell
dotnet tool update --global Lunaris.Lunapack.Luna
npm install --global @lunarisdigitalsolutions/lunapack@latest
docker pull ghcr.io/lunarisdigitalsolutions/lunapack:latest
```

## Enable tab completion

Install completion for the current shell:

```powershell
luna completions script --install
```

Luna previews the profile change and asks for confirmation. Restart the shell
after accepting it. See [Enable tab completion](cli/commands.md#enable-tab-completion)
for manual setup and supported shells.

## Use LunaPack from your coding agent

To let an agent find and preview packs before project files change, install the
[Luna CLI skill](luna-cli-skill.md). The skill uses this same `luna` executable;
it does not replace it.
