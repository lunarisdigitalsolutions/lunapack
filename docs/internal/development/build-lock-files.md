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
[ADR-0119](../architecture/adr/0119-pin-the-exact-dotnet-sdk-for-locked-restores.md)
records the reasons.

The pin exists because the SDK decides part of the restore graph. For Native
AOT it adds `Microsoft.DotNet.ILCompiler`, the `runtime.<rid>` ILCompiler
packages, and `Microsoft.NET.ILLink.Tasks` at the version of its bundled
runtime. SDK `11.0.101` requests `11.0.1`, for example. The CLI lock file
records these versions for every release runtime, so another SDK patch makes
locked restore fail with `NU1004`.

Install the pinned SDK from the repository root with the official
[dotnet-install script](https://learn.microsoft.com/dotnet/core/tools/dotnet-install-script),
or pick the same version from the
[.NET download page](https://dotnet.microsoft.com/download/dotnet):

```powershell
./dotnet-install.ps1 -JSonFile global.json
```

```bash
./dotnet-install.sh --jsonfile global.json
```

SDK versions install side by side, so the pinned SDK does not replace a newer
one that other repositories use.

In CI, every workflow and action passes `global.json` to `actions/setup-dotnet`
through `global-json-file`. With roll-forward disabled the action installs
that exact version, and SDKs preinstalled on the runner image are ignored. Do
not add a `dotnet-version` input.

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
another SDK is selected, roll-forward is enabled, or a lock entry differs. On
failure it prints the installation and refresh steps.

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

- A pull request that changes only `global.json` or only the lock files fails
  the check. That is intended.
- The check covers the SDK-implied Native AOT packages in the CLI lock file.
  Locked restore remains the complete validation and still runs everywhere.
- Restore in locked mode without `--runtime`. A runtime-specific locked restore
  fails by design because the lock covers all release runtimes
  ([ADR-0023](../architecture/adr/0023-validate-cli-locks-before-runtime-builds.md)).
- The pin affects repository builds only. Native release archives remain
  self-contained, and packs that write their own `global.json` keep their own
  policy.
