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

    private static PackPlanScenario Create(string name)
    {
        string[] installDemo = ["install", "demo", "--parameter", $"token={ParameterSentinel}"];
        return name switch
        {
            "install-clean" or "install-unmanaged-target" or "install-policy-denied" => new()
            {
                Command = installDemo,
            },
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
            "install-parameter-missing" => new() { Command = ["install", "demo"] },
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
            "uninstall-source-unavailable" => new() { Command = ["uninstall", "hooked"] },
            "update-source-not-approved" => new() { Command = ["update", "external"] },
            "update-no-changes" => new() { Command = ["update"] },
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
            "uninstall-modified" or "uninstall-shared" => new() { Command = ["uninstall", "demo"] },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
    }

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
            case "update-source-not-approved":
                WritePack("external", "0.9.0", string.Empty);
                await RunAsync(Workspace.Path, "install", "external");
                await WriteExternalAsync();
                return;
            case "install-external-source":
                await WriteExternalAsync();
                break;
        }

        if (!name.StartsWith("install", StringComparison.Ordinal))
        {
            await PrepareInstalledAsync(name);
        }
    }

    private async Task PrepareInstalledAsync(string name)
    {
        if (name is "uninstall-shared")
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
            case "uninstall-source-unavailable":
                Directory.Delete(Path.Combine(Workspace.Path, "source", "hooked"), recursive: true);
                break;
            case "uninstall-modified":
                WriteProjectFile("docs/guide.txt", "edited by the user");
                break;
        }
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

    private void WriteHooked(string version)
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
            "hooked",
            version,
            $"hooks:\n{hooks}managedFiles:\n  - source: hooked.txt\n    target: hooked.txt\n"
        );
        WritePackFile("hooked", "hooked.txt", $"hooked {version}\n");
        WritePackFile("hooked", "next.md", $"# Next\n\n{ContentSentinel}\n");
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
        WritePack(
            "external",
            "1.0.0",
            $"sources:\n  upstream:\n    type: git\n    url: '{RepositoryPath}'\n    ref: refs/heads/main\nmanagedFiles:\n  - source: upstream\n    path: standards/external.txt\n    target: external.txt\n"
        );
    }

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
