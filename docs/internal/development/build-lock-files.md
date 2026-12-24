# Build and Lock Files

The CLI lock file covers every release runtime that the CLI project declares
in `RuntimeIdentifiers`.

Local CLI builds first restore the project in locked mode without selecting a
runtime, then build the selected runtime with `--no-restore`. The default
`Build CLI` VS Code task, `./build.ps1`, and `./build.sh` use this sequence.
Both scripts always publish into the repository `publish` directory.

On Bash or Zsh, run `./build.sh --add-to-path` to prepend the publish directory
to `PATH`. The script writes a guarded entry to `.bashrc`, `.zshrc`, or
`.profile` only when the directory is not already present. Start a new shell or
source the reported profile because a child script cannot change its parent
shell environment.

On PowerShell, run `./build.ps1 -AddToPath`. The script updates the current
process PATH and, on Windows, the user PATH. Existing exact directory entries
are left unchanged.

GitHub Actions uses the same sequence. It validates the complete lock file,
then builds the requested runtime identifier without restoring. A pipeline may
therefore build one runtime, such as `win-x64`, while verifying lock data for
every supported target.

When intentionally changing package dependencies, refresh the lock file with:

```powershell
dotnet restore projects/cli/src/Lunapack.Cli/Lunapack.Cli.csproj --force-evaluate
```

Commit the updated `packages.lock.json`, then run the default build task or
one of the build scripts to verify it.

## SDK selection

`global.json` pins one .NET SDK version and sets `rollForward` to `disable`.
Developers and CI build with exactly that SDK. The dotnet host rejects any
other installed version, including a newer patch of the same feature band.
[ADR-0120](../architecture/adr/0120-pin-the-exact-dotnet-sdk-for-locked-restores.md)
records the reasons.

The pin exists because the SDK decides part of the restore graph. For Native
AOT it adds `Microsoft.DotNet.ILCompiler`, the `runtime.<rid>` ILCompiler
packages, and `Microsoft.NET.ILLink.Tasks` at the version of its bundled
runtime. SDK `11.0.101` requests `11.0.1`, for example. The CLI lock file
records these versions for every release runtime, so another SDK patch makes
locked restore fail with `NU1004`.

In CI, every workflow and action passes `global.json` to `actions/setup-dotnet`
through `global-json-file`. With roll-forward disabled the action installs
that exact version, and SDKs preinstalled on the runner image are ignored. Do
not add a `dotnet-version` input.

### Install the pinned SDK

Install the version that `sdk.version` in `global.json` names. The examples
use `11.0.101`. SDK versions install side by side, so the pinned SDK does not
replace a newer one that other repositories use.

Prefer a machine-wide installation. It works in every new shell without
further setup:

- Download the installer for the exact version from the
  [.NET 11 download page](https://dotnet.microsoft.com/download/dotnet/11.0).
  The page lists every SDK release.
- On Windows, WinGet installs an exact version:

  ```powershell
  winget install Microsoft.DotNet.SDK.11 --version 11.0.101
  ```

- Package managers that offer only the newest patch cannot install an older
  pin. Use the download page or the script below instead.

Run `dotnet --list-sdks` to confirm that the pinned version is listed.

Without administrator rights, use the official
[dotnet-install script](https://learn.microsoft.com/dotnet/core/tools/dotnet-install-script).
Microsoft intends it for CI. It copies the SDK into a directory, registers
nothing, and changes `PATH` only for the session that runs it. Run these
commands from the repository root.

Windows PowerShell:

```powershell
Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile "$env:TEMP/dotnet-install.ps1"
& "$env:TEMP/dotnet-install.ps1" -JSonFile global.json -InstallDir "$HOME/.dotnet"
$env:DOTNET_ROOT = "$HOME/.dotnet"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
```

Linux and macOS:

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
bash /tmp/dotnet-install.sh --jsonfile global.json --install-dir "$HOME/.dotnet"
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
```

The last two lines put that directory's `dotnet` ahead of a machine-wide one.
They apply to the current shell only. A new shell selects the machine-wide
`dotnet` again and the check fails, so add both lines to your shell profile to
keep the setting. That `dotnet` finds only the SDKs in its own directory;
install any other version you need there as well. If the directory already
holds a newer SDK, add `-SkipNonVersionedFiles` (`--skip-non-versioned-files`
in Bash) so that older host files do not replace the newer ones.

### Check the alignment

Run the check from the repository root:

```powershell
pwsh ./scripts/Test-DotnetSdkAlignment.ps1
```

It reports the SDK that `global.json` requests, the SDK that the dotnet host
selects, the Native AOT package versions that SDK implies, and the versions
recorded for each target in
`projects/cli/src/Lunapack.Cli/packages.lock.json`. It changes no files. It
exits with `0` when everything agrees and with `1` when the SDK is missing,
another SDK is selected, roll-forward is enabled, or a lock entry differs. It
also exits with `1` when it cannot read `global.json`, the lock file, or the
project evaluation, and when the lock file records a package whose ID contains
`ILCompiler` or `ILLink` but is none of the packages above. On failure it
prints each problem on one line, followed by the installation and refresh
steps.

The script requires PowerShell 7.4 or later. It compares package IDs and the
`rollForward` value without regard to case, as NuGet and the dotnet host do.

CI actions run the check before every locked restore. `build.ps1` and
`test.ps1` run it first. `build.sh` and `test.sh` run it when `pwsh` is on
`PATH` and otherwise go straight to the locked restore.

### Update the SDK

Change the SDK only on purpose, and change the pin and the locks in one commit:

1. Install the new SDK.
2. Set `sdk.version` in `global.json` to it. Keep `"rollForward": "disable"`.
3. Refresh every lock file:

   ```powershell
   dotnet restore projects/cli/src/Lunapack.slnx --force-evaluate
   ```

4. Confirm the result:

   ```powershell
   pwsh ./scripts/Test-DotnetSdkAlignment.ps1
   dotnet restore projects/cli/src/Lunapack.slnx --locked-mode
   ```

5. Review the lock diff. An SDK patch normally changes only the three package
   families above.
6. Commit `global.json` and the changed `packages.lock.json` files together,
   then run the build and the test suites.

Nothing updates the pin automatically. Dependabot covers NuGet, npm, and
GitHub Actions; it does not change `global.json` or the SDK-implied lock
entries. Check the monthly .NET servicing releases and apply security patches
with this procedure.

### Limits

- A pull request that changes `sdk.version` without the SDK-implied lock
  entries, or those entries without `sdk.version`, fails the check. That is
  intended. Lock changes for other packages do not affect it.
- This repository's `global.json` deliberately differs from the `dotnet-sdk-10`
  pack that manages it. The pack merges its own `sdk.version` and
  `"rollForward": "latestPatch"` for consuming projects. If applying or
  updating packs rewrites those values here, the check and
  `dotnet-sdk-alignment.test.mjs` fail. Restore the pinned `sdk.version` and
  `"rollForward": "disable"` before you commit.
- The check covers the SDK-implied Native AOT packages in the CLI lock file.
  Locked restore remains the complete validation and still runs everywhere.
- Restore in locked mode without `--runtime`. A runtime-specific locked restore
  fails by design because the lock covers all release runtimes
  ([ADR-0023](../architecture/adr/0023-validate-cli-locks-before-runtime-builds.md)).
- The pin affects repository builds only. Native release archives remain
  self-contained, and packs that write their own `global.json` keep their own
  policy.
