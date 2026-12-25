using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests;

[NotInParallel]
public sealed class CliHelpDocumentationTests
{
    private static readonly HelpContract[] _commands =
    [
        new("init"),
        new("completions script", "[<shell>]"),
        new("config set", "<key> <value>", ["--project", "--local", "--user-project", "--global"]),
        new("config list", null, ["--project", "--local", "--user-project", "--global"]),
        new("config remove", "<key>", ["--project", "--local", "--user-project", "--global"]),
        new("variables list"),
        new("variables set", "<name> <value>"),
        new("variables rm", "<name>"),
        new("remap list"),
        new("remap set", "<directory|file> <target> <new-target>"),
        new("remap rm", "<directory|file> <target>"),
        new("sources add local", "<name> <path>"),
        new("sources add git", "<name> <repository-url>", ["--ref", "-r", "--path", "-p"]),
        new("sources add oci", "<name> <registry-url>", ["--path", "-p", "--username"]),
        new(
            "sources add github",
            "<name> <organization/repository>",
            ["--ref", "-r", "--path", "-p"]
        ),
        new("sources list"),
        new("sources rm", "<name>"),
        new("trust source", "<name>...", ["--project", "--global"]),
        new("trust pack", "<id>... --source <name>", ["--source", "-s", "--project", "--global"]),
        new("trust list", null, ["--global"]),
        new("trust revoke source", "<name>...", ["--project", "--global"]),
        new(
            "trust revoke pack",
            "<id>... --source <name>",
            ["--source", "-s", "--project", "--global"]
        ),
        new(
            "discover",
            null,
            ["--versions", "-v", "--allow-draft", "--only-composites", "--show-all", "--format"]
        ),
        new(
            "search",
            "<term>",
            ["--versions", "-v", "--allow-draft", "--only-composites", "--show-all", "--format"]
        ),
        new("validate", "<pack-reference>", ["--format"]),
        new("pack validate", null, ["--allow-hidden-characters"]),
        new("publish", "<folder> --target <source>", ["--target", "--allow-hidden-characters"]),
        new("inspect", "<pack-reference>"),
        new(
            "pack add hook script command",
            "<event> <command> [<arguments>...]",
            ["--description", "-d", "--replace"]
        ),
        new(
            "pack add hook script file",
            "<event> <file> <runner> [<arguments>...]",
            ["--description", "-d", "--replace"]
        ),
        new("pack add hook instruction", "<event> <file>", ["--templating", "--replace"]),
        new(
            "pack add reference",
            "<id> <version>",
            ["--parameter", "-p", "--condition", "-c", "--disable-hook", "--replace"]
        ),
        new("pack rm hook", "<event> <position>"),
        new("pack hooks"),
        new("pack set parameter", "<name> <type>", ["--required", "--required-when"]),
        new(
            "install",
            "<pack-reference> [<pack-reference>...]",
            [
                "--dry-run",
                "-D",
                "--format",
                "--no-file-change-output",
                "--destination",
                "-d",
                "--adopt-existing",
                "-a",
                "--remap-directory",
                "--remap-file",
                "--save-remap",
                "--parameter",
                "-p",
                "--prompt-parameters",
                "--skip-parameters",
                "--no-variables",
                "-nv",
                "--skip-variable",
                "-sv",
                "--scripts",
                "--skip-instructions",
                "--allow-hidden-characters",
            ]
        ),
        new("uninstall", "<pack-reference> [<pack-reference>...]", ["--dry-run", "-D", "--format"]),
        new("outdated", null, ["--offline", "--format"]),
        new(
            "update",
            "[<pack-reference>...]",
            [
                "--dry-run",
                "-D",
                "--format",
                "--no-file-change-output",
                "--prompt",
                "-p",
                "--prompt-parameters",
                "--skip-parameters",
                "--parameter",
                "--no-variables",
                "-nv",
                "--skip-variable",
                "-sv",
                "--remap-directory",
                "--remap-file",
                "--save-remap",
                "--scripts",
                "--skip-instructions",
                "--allow-hidden-characters",
            ]
        ),
        new("mv", "<source> <target>", ["--save-remap"]),
        new("audit", null, ["--strict", "--fail-fast", "--format"]),
        new("hooks history", null, ["--limit"]),
    ];

    [Test]
    public async Task PublicCommands_WhenDocumented_MatchLiveHelp()
    {
        var documentation = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "TestData", "commands.md")
        );

        foreach (var contract in _commands)
        {
            using var workspace = new TestWorkspace(ansiConsole: new SpectreTestConsole());
            var commandPath = contract.Command.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            await using var output = new StringWriter();
            var exitCode = await workspace.Application.RunAsync(
                [.. commandPath, "--help"],
                workspace.Path,
                output
            );

            await Assert.That(exitCode).IsEqualTo(0).Because(contract.Command);
            await Assert
                .That(documentation)
                .Contains($"`luna {contract.Command}{FormatArguments(contract.Arguments)}");
            foreach (var option in contract.Options)
            {
                await Assert.That(output.ToString()).Contains(option).Because(contract.Command);
                await Assert.That(documentation).Contains(option).Because(contract.Command);
            }
        }
    }

    [Test]
    public async Task PackAuthoringGuidance_WhenDocumented_ContainsNoLegacyScriptCommands()
    {
        var documentation = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "TestData", "commands.md")
        );

        await Assert.That(documentation).DoesNotContain("luna pack add script");
        await Assert.That(documentation).DoesNotContain("luna pack rm script");
        await Assert.That(documentation).DoesNotContain("luna pack scripts");
    }

    [Test]
    public async Task Scenario_LifecycleCommandsRequestHelp_DescribeRuntimeGuardrails()
    {
        foreach (var command in new[] { "install", "uninstall", "update" })
        {
            using var workspace = new TestWorkspace(ansiConsole: new SpectreTestConsole());
            await using var output = new StringWriter();

            var exitCode = await workspace.Application.RunAsync(
                [command, "--help"],
                workspace.Path,
                output
            );

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(output.ToString()).Contains("inherited environment names");
            await Assert.That(output.ToString()).Contains("per-hook timeouts");
        }
    }

    [Test]
    public async Task GlobalOptions_WhenDocumented_MatchLiveHelp()
    {
        var documentation = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "TestData", "commands.md")
        );
        using var workspace = new TestWorkspace(ansiConsole: new SpectreTestConsole());

        await using var output = new StringWriter();
        var exitCode = await workspace.Application.RunAsync(["--help"], workspace.Path, output);

        await Assert.That(exitCode).IsEqualTo(0);
        var options = new[]
        {
            "--workspace",
            "-w",
            "--log-level",
            "-ll",
            "--suppress-next-steps",
            "--help",
        };
        foreach (var option in options)
        {
            await Assert.That(output.ToString()).Contains(option);
            await Assert.That(documentation).Contains(option);
        }
    }

    private static string FormatArguments(string? arguments) =>
        arguments is null ? string.Empty : $" {arguments}";

    private sealed record HelpContract(
        string Command,
        string? Arguments = null,
        IReadOnlyList<string>? DocumentedOptions = null
    )
    {
        public IReadOnlyList<string> Options { get; } = DocumentedOptions ?? [];
    }
}
