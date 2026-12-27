using System.Globalization;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

/// <summary>
/// One lifecycle command in a prepared workspace, whose plan is checked in as a JSON document.
/// </summary>
internal sealed class PackPlanScenario : IDisposable
{
    public const string HookMarker = "hook-ran.txt";
    public const string HookSentinel = "hook-command-sentinel";
    public const string ParameterSentinel = "parameter-value-sentinel";
    public const string ContentSentinel = "file-content-sentinel";

    private readonly TestWorkspace _repository = new();

    private PackPlanScenario() { }

    public TestWorkspace Workspace { get; } = new();

    public string RepositoryPath => _repository.Path;

    /// <summary>Gets the command line without options that select a preview.</summary>
    public required string[] Command { get; init; }

    /// <summary>
    /// Gets the options that approve what a preview only announces. The real command cannot ask
    /// without a terminal.
    /// </summary>
    public string[] Consent { get; init; } = [];

    /// <summary>
    /// Gets the message with which the real command refuses to run, or null when it succeeds. The
    /// text preview of a rejected plan has the same message.
    /// </summary>
    public string? RealError { get; init; }

    public bool RunsScripts => Consent.Contains("run", StringComparer.Ordinal);

    public static async Task<PackPlanScenario> CreateAsync(string name)
    {
        var scenario = Create(name);
        try
        {
            await scenario.PrepareAsync(name);
            return scenario;
        }
        catch
        {
            scenario.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Workspace.Dispose();
        _repository.Dispose();
    }

    public static async Task<CliResult> RunAsync(string directory, params string[] arguments)
    {
        var result = await CliProcess.InvokeAsync(directory, arguments);
        await Assert
            .That(result.ExitCode)
            .IsEqualTo(0)
            .Because(
                $"{string.Join(' ', arguments)}: {result.StandardOutput}{result.StandardError}"
            );
        return result;
    }

    private static PackPlanScenario Create(string name) =>
        name.StartsWith("install", StringComparison.Ordinal)
            ? CreateInstall(name)
            : CreateForInstalled(name);

    private static PackPlanScenario CreateInstall(string name)
    {
        string[] installDemo = ["install", "demo", "--parameter", $"token={ParameterSentinel}"];
        return name switch
        {
            "install-clean" => new() { Command = installDemo },
            "install-unmanaged-target" => new()
            {
                Command = installDemo,
                RealError =
                    "Target 'docs/guide.txt' already exists and is not managed by LunaPack.",
            },
            "install-policy-denied" => new()
            {
                Command = installDemo,
                RealError = "Project policy",
            },
            "install-state-too-large" => new()
            {
                Command = installDemo,
                RealError = "lunapack-lock.yml serialized content exceeds its 190 byte limit",
            },
            "install-existing-targets" => new() { Command = ["install", "strategies"] },
            "install-remapped" => new()
            {
                Command =
                [
                    .. installDemo,
                    "--remap-file",
                    "docs/guide.txt=handbook/guide.txt",
                    "--remap-file",
                    "docs/legacy.txt=@ignore",
                ],
            },
            "install-parameter-missing" => new()
            {
                Command = ["install", "demo"],
                RealError =
                    "Cannot prompt for required parameter 'token' because the terminal is not interactive.",
            },
            "install-hook-blocked" => new() { Command = ["install", "hooked"] },
            "install-hook-confirmation" => new()
            {
                Command = ["install", "hooked"],
                Consent = ["--scripts", "run"],
            },
            "install-external-source" => new()
            {
                Command = ["install", "external"],
                Consent = ["--accept-sources"],
            },
            "install-hook-runtime-condition" => new() { Command = ["install", "conditional"] },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
    }

    private static PackPlanScenario CreateForInstalled(string name) =>
        name switch
        {
            "uninstall-source-unavailable" => new() { Command = ["uninstall", "hooked"] },
            "update-known-source" => new() { Command = ["update", "external"] },
            "update-new-source" or "update-source-only" => new()
            {
                Command = ["update", "external"],
                Consent = ["--accept-sources"],
            },
            "update-source-only-state-too-large" => new()
            {
                Command = ["update", "external"],
                Consent = ["--accept-sources"],
                RealError = "lunapack-lock.yml serialized content exceeds its",
            },
            "update-no-changes" => new() { Command = ["update"] },
            "update-hook-confirmation" => new()
            {
                Command = ["update", "hooked"],
                Consent = ["--scripts", "run"],
            },
            "update-files" => new()
            {
                Command = ["update", "--parameter", $"token={ParameterSentinel}"],
                Consent = ["--scripts", "run"],
            },
            "update-local-edit-preserved" or "update-local-edit-overwritten" => new()
            {
                Command = ["update", "demo", "--parameter", $"token={ParameterSentinel}"],
            },
            "uninstall-clean" => new()
            {
                Command = ["uninstall", "hooked"],
                Consent = ["--scripts", "run"],
            },
            "update-strategies" => new() { Command = ["update", "strategies"] },
            "update-renamed" => new()
            {
                Command = ["update", "hooked", "--parameter", $"token={ParameterSentinel}"],
                Consent = ["--scripts", "skip"],
            },
            "update-source-switch" => new()
            {
                Command = ["update", "base@2.0.0"],
                Consent = ["--accept-sources"],
                RealError = "Source switch for pack 'base' was not confirmed.",
            },
            "uninstall-modified" => new()
            {
                Command = ["uninstall", "demo"],
                RealError = "Managed target 'docs/guide.txt' has changed.",
            },
            "uninstall-shared" => new() { Command = ["uninstall", "demo"] },
            "uninstall-strategies" => new() { Command = ["uninstall", "strategies"] },
            "uninstall-kept-dependency" => new() { Command = ["uninstall", "base"] },
            "uninstall-unused-source" => new() { Command = ["uninstall", "external"] },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    private async Task PrepareAsync(string name)
    {
        WriteBase("1.0.0");
        WriteDemo("1.0.0", guide: "guide one", ["config", "guide", "legacy"]);
        WriteHooked("1.0.0");
        await RunAsync(Workspace.Path, "init");
        await RunAsync(Workspace.Path, "sources", "add", "local", "local", "source");
        switch (name)
        {
            case "install-unmanaged-target":
                WriteProjectFile("docs/guide.txt", "written by the user");
                break;
            case "install-policy-denied":
                WritePolicy();
                break;
            case "install-hook-blocked":
                await RunAsync(Workspace.Path, "trust", "scripts", "deny", "--project");
                break;
            case "install-hook-runtime-condition":
                WritePack(
                    "conditional",
                    "1.0.0",
                    "hooks:\n  postInstall:\n    - type: instruction\n      file: next.md\n      condition: previousScriptState() == \"failed\"\n"
                );
                WritePackFile("conditional", "next.md", $"# Next\n\n{ContentSentinel}\n");
                break;
            case "update-new-source":
                WritePack("external", "0.9.0", string.Empty);
                await RunAsync(Workspace.Path, "install", "external");
                await WriteExternalAsync();
                return;
            case "install-external-source":
                await WriteExternalAsync();
                break;
            case "uninstall-unused-source"
            or "update-known-source"
            or "update-source-only"
            or "update-source-only-state-too-large":
                await PrepareExternalAsync(name);
                return;
            case "update-source-switch":
                await RunAsync(Workspace.Path, "install", "base");
                WriteProjectFile(
                    "second/base/pack.yml",
                    "id: base\nversion: 2.0.0\nlicense: MIT\nauthor: LunaPack Tests\nmanagedFiles:\n  - source: base.txt\n    target: base.txt\n"
                );
                WriteProjectFile("second/base/base.txt", "base 2.0.0");
                await RunAsync(Workspace.Path, "sources", "add", "local", "second", "second");
                return;
            case "update-hook-confirmation":
                await RunAsync(Workspace.Path, "install", "hooked", "--scripts", "skip");
                WriteHooked("1.0.100");
                return;
            case "install-state-too-large":
                await RunAsync(
                    Workspace.Path,
                    "config",
                    "set",
                    "resource-limits.lock-file-bytes",
                    "190"
                );
                break;
            case "install-existing-targets":
                WriteStrategies("1.0.0");
                WriteStrategyTargets();
                break;
            case "update-strategies" or "uninstall-strategies":
                await PrepareStrategiesAsync(name);
                return;
        }

        if (!name.StartsWith("install", StringComparison.Ordinal))
        {
            await PrepareInstalledAsync(name);
        }
    }

    private async Task PrepareInstalledAsync(string name)
    {
        if (name is "uninstall-shared" or "uninstall-kept-dependency")
        {
            await RunAsync(Workspace.Path, "install", "base");
        }

        await RunAsync(
            Workspace.Path,
            "install",
            "demo",
            "--parameter",
            $"token={ParameterSentinel}"
        );
        await RunAsync(Workspace.Path, "install", "hooked", "--scripts", "skip");
        switch (name)
        {
            case "update-files":
                WriteBase("1.1.0");
                WriteDemo("2.0.0", guide: "guide two", ["config", "guide", "new"], base1: "1.1.0");
                WriteHooked("1.0.1");
                break;
            case "update-local-edit-preserved":
                WriteDemo("2.0.0", guide: "guide one", ["config", "guide", "new"]);
                WriteProjectFile("docs/guide.txt", "edited by the user");
                WriteProjectFile("docs/legacy.txt", "edited by the user");
                break;
            case "update-local-edit-overwritten":
                WriteDemo("2.0.0", guide: "guide two", ["config", "guide", "legacy"]);
                WriteProjectFile("docs/guide.txt", "edited by the user");
                break;
            case "update-renamed":
                Directory.Delete(Path.Combine(Workspace.Path, "source", "hooked"), recursive: true);
                WriteHooked("1.0.0", id: "renamed", redirects: "replaces:\n  - hooked\n");
                break;
            case "uninstall-source-unavailable":
                Directory.Delete(Path.Combine(Workspace.Path, "source", "hooked"), recursive: true);
                break;
            case "uninstall-modified":
                WriteProjectFile("docs/guide.txt", "edited by the user");
                break;
        }
    }

    private async Task PrepareExternalAsync(string name)
    {
        await WriteExternalAsync();
        await RunAsync(Workspace.Path, "install", "external", "--accept-sources");
        if (name is "update-known-source")
        {
            WriteExternalPack("1.1.0", "moved.txt");
        }
        else if (name.StartsWith("update-source-only", StringComparison.Ordinal))
        {
            // The other branch has the same content, so only the source itself changes.
            await GitProcess.InvokeAsync(RepositoryPath, "branch", "mirror");
            WriteExternalPack("1.0.0", "external.txt", "upstream-mirror", "mirror");
        }

        if (name is "update-source-only-state-too-large")
        {
            // The current lock file just fits. The longer source name does not.
            var lockFile = new FileInfo(Path.Combine(Workspace.Path, "lunapack-lock.yml"));
            await RunAsync(
                Workspace.Path,
                "config",
                "set",
                "resource-limits.lock-file-bytes",
                lockFile.Length.ToString(CultureInfo.InvariantCulture)
            );
        }
    }

    private async Task PrepareStrategiesAsync(string name)
    {
        WriteStrategies("1.0.0");
        await RunAsync(Workspace.Path, "install", "strategies");
        if (name is "update-strategies")
        {
            WriteStrategies("2.0.0");
            WriteStrategyTargets();
            WriteProjectFile("backup.txt", "written by the user\n");
            return;
        }

        File.Delete(Path.Combine(Workspace.Path, "backup.txt"));
    }

    /// <summary>
    /// Writes a pack with one file for each strategy that treats an existing target differently.
    /// </summary>
    private void WriteStrategies(string version)
    {
        (string File, string Type, string Method, string Content)[] files =
        [
            ("backup.txt", "copy", "backup-and-overwrite", $"backup {version}\n"),
            ("kept.txt", "copy", "skip-if-exists", $"kept {version}\n"),
            ("notes.md", "merge", "section", $"<!-- start -->\nnotes {version}\n<!-- end -->\n"),
            ("settings.json", "merge", "json", $"{{\"pack\": \"{version}\"}}\n"),
        ];
        WritePack(
            "strategies",
            version,
            "managedFiles:\n"
                + string.Concat(
                    files.Select(file =>
                        $"  - source: {file.File}\n    target: {file.File}\n    strategy:\n      type: {file.Type}\n      method: {file.Method}\n"
                    )
                )
        );
        foreach (var file in files)
        {
            WritePackFile("strategies", file.File, file.Content);
        }
    }

    private void WriteStrategyTargets()
    {
        WriteProjectFile("kept.txt", "written by the user\n");
        WriteProjectFile("notes.md", "# Written by the user\n");
        WriteProjectFile("settings.json", "{\"user\": true}\n");
    }

    private void WriteBase(string version)
    {
        WritePack(
            "base",
            version,
            "managedFiles:\n  - source: base.txt\n    target: base.txt\n  - source: ignore.txt\n    target: .gitignore\n    strategy:\n      type: merge\n      method: lines\n"
        );
        WritePackFile("base", "base.txt", $"base {version}");
        WritePackFile("base", "ignore.txt", "bin/\n");
    }

    private void WriteDemo(string version, string guide, string[] files, string base1 = "1.0.0")
    {
        var managedFiles = string.Concat(
            files.Select(file =>
                $"  - source: {file}.txt\n    target: docs/{file}.txt\n    template: {(file is "config" ? "true" : "false")}\n"
            )
        );
        WritePack(
            "demo",
            version,
            $"packs:\n  - id: base\n    version: {base1}\nparameters:\n  token:\n    type: string\n    required: true\nmanagedFiles:\n{managedFiles}  - source: ignore.txt\n    target: .gitignore\n    strategy:\n      type: merge\n      method: lines\n"
        );
        WritePackFile("demo", "config.txt", "token {{ token }}\n");
        WritePackFile("demo", "guide.txt", $"{guide} {ContentSentinel}\n");
        WritePackFile("demo", "legacy.txt", "legacy\n");
        WritePackFile("demo", "new.txt", "new\n");
        WritePackFile("demo", "ignore.txt", "bin/\nobj/\n");
    }

    private void WriteHooked(string version, string id = "hooked", string redirects = "")
    {
        var (shell, option) = OperatingSystem.IsWindows() ? ("cmd", "/c") : ("sh", "-c");
        string[] events =
        [
            "preInstall",
            "postInstall",
            "preUpdate",
            "postUpdate",
            "preUninstall",
            "postUninstall",
        ];
        var hooks = string.Concat(
            events.Select(name =>
                $"  {name}:\n    - type: script\n      command: {shell}\n      arguments: ['{option}', 'echo {HookSentinel} > {HookMarker}']\n    - type: instruction\n      file: next.md\n"
            )
        );
        WritePack(
            id,
            version,
            $"{redirects}hooks:\n{hooks}managedFiles:\n  - source: hooked.txt\n    target: hooked.txt\n"
        );
        WritePackFile(id, "hooked.txt", $"hooked {version}\n");
        WritePackFile(id, "next.md", $"# Next\n\n{ContentSentinel}\n");
    }

    private async Task WriteExternalAsync()
    {
        Directory.CreateDirectory(Path.Combine(RepositoryPath, "standards"));
        File.WriteAllText(
            Path.Combine(RepositoryPath, "standards", "external.txt"),
            ContentSentinel
        );
        await GitProcess.InvokeAsync(RepositoryPath, "init", "--initial-branch=main");
        await GitProcess.InvokeAsync(RepositoryPath, "add", ".");
        await GitProcess.InvokeAsync(
            RepositoryPath,
            "-c",
            "user.email=lunapack@example.test",
            "-c",
            "user.name=Lunapack Test",
            "commit",
            "--quiet",
            "-m",
            "Initial content"
        );
        WriteExternalPack("1.0.0", "external.txt");
    }

    private void WriteExternalPack(
        string version,
        string target,
        string source = "upstream",
        string branch = "main"
    ) =>
        WritePack(
            "external",
            version,
            $"sources:\n  {source}:\n    type: git\n    url: '{RepositoryPath}'\n    ref: refs/heads/{branch}\nmanagedFiles:\n  - source: {source}\n    path: standards/external.txt\n    target: {target}\n"
        );

    private void WritePolicy() =>
        File.AppendAllText(
            Path.Combine(Workspace.Path, "lunapack.yml"),
            "\npolicy:\n  version: 1\n  enforcement: block\n  sources:\n    deny:\n      - type: local\n        path: source\n"
        );

    private void WritePack(string id, string version, string body) =>
        WritePackFile(
            id,
            "pack.yml",
            $"id: {id}\nversion: {version}\nlicense: MIT\nauthor: LunaPack Tests\n{body}"
        );

    private void WritePackFile(string id, string fileName, string content) =>
        WriteProjectFile($"source/{id}/{fileName}", content);

    private void WriteProjectFile(string relativePath, string content)
    {
        var path = Path.Combine(Workspace.Path, relativePath);
        Directory.CreateDirectory(
            Path.GetDirectoryName(path)
                ?? throw new InvalidOperationException("A project file must have a directory.")
        );
        File.WriteAllText(path, content);
    }
}
