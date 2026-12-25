using System.CommandLine;
using Lunapack.Cli.Application;

namespace Lunapack.Cli.UnitTests.Application;

[NotInParallel]
public sealed class UnknownOptionValidationTests
{
    /// <summary>
    /// Commands whose repeated argument may contain values that start with a dash.
    /// </summary>
    private static readonly string[] _exemptCommands =
    [
        // Script arguments are passed on to the script.
        "pack add hook script command",
        "pack add hook script file",
        // Source names have no syntax rule. Unconfigured names fail before trust changes.
        "trust source",
        "trust revoke source",
    ];

    [Test]
    [Arguments("--bogus")]
    [Arguments("--bogus=value")]
    [Arguments("-D")]
    [Arguments("-")]
    public async Task RejectUnknownOptions_WhenValueStartsWithDash_ReportsParseError(string token)
    {
        var parseResult = CreateRootCommand().Parse(["first", token, "last"]);

        await Assert
            .That(parseResult.Errors.Select(error => error.Message))
            .IsEquivalentTo([$"Unrecognized command or argument '{token}'."]);
    }

    [Test]
    public async Task RejectUnknownOptions_WhenSeveralOptionsAreUnknown_ReportsEach()
    {
        var parseResult = CreateRootCommand().Parse(["--first", "pack", "--second"]);

        await Assert
            .That(parseResult.Errors.Select(error => error.Message))
            .IsEquivalentTo([
                "Unrecognized command or argument '--first'.",
                "Unrecognized command or argument '--second'.",
            ]);
    }

    [Test]
    public async Task RejectUnknownOptions_WhenValuesAreReferences_AcceptsThem()
    {
        var parseResult = CreateRootCommand()
            .Parse(["dotnet-sdk", "--known", "dotnet-sdk@1.0.0-beta.1"]);

        await Assert.That(parseResult.Errors).IsEmpty();
        await Assert
            .That(parseResult.GetValue<string[]>("reference"))
            .IsEquivalentTo(["dotnet-sdk", "dotnet-sdk@1.0.0-beta.1"]);
    }

    [Test]
    public async Task Commands_WhenArgumentAcceptsSeveralValues_RejectUnknownOptions()
    {
        using var workspace = new TestWorkspace();
        var commands = await FindCommandsWithRepeatedArgumentAsync(workspace, []);

        await Assert.That(commands).Contains("install");
        await Assert.That(commands).Contains("update");
        await Assert.That(commands).Contains("uninstall");
        await Assert.That(_exemptCommands.Except(commands, StringComparer.Ordinal)).IsEmpty();
        foreach (var command in commands.Except(_exemptCommands, StringComparer.Ordinal))
        {
            await using var output = new StringWriter();
            await using var error = new StringWriter();

            var exitCode = await workspace.Application.RunAsync(
                [.. command.Split(' '), "value", "--bogus"],
                workspace.Path,
                output,
                error
            );

            await Assert.That(exitCode).IsEqualTo(1).Because(command);
            await Assert
                .That(error.ToString())
                .Contains("Unrecognized command or argument '--bogus'.")
                .Because(command);
        }
    }

    private static RootCommand CreateRootCommand()
    {
        var argument = new Argument<string[]>("reference") { Arity = ArgumentArity.OneOrMore };
        argument.RejectUnknownOptions();
        return new RootCommand { argument, new Option<bool>("--known") };
    }

    private static async Task<List<string>> FindCommandsWithRepeatedArgumentAsync(
        TestWorkspace workspace,
        string[] commandPath
    )
    {
        await using var output = new StringWriter();
        await workspace.Application.RunAsync([.. commandPath, "--help"], workspace.Path, output);
        var lines = output.ToString().ReplaceLineEndings("\n").Split('\n');

        var commands = new List<string>();
        if (GetSection(lines, "Usage:").Any(line => line.Contains("...", StringComparison.Ordinal)))
        {
            commands.Add(string.Join(' ', commandPath));
        }

        foreach (var line in GetSection(lines, "Commands:"))
        {
            var name = line.Trim().Split(' ', ',')[0];
            commands.AddRange(
                await FindCommandsWithRepeatedArgumentAsync(workspace, [.. commandPath, name])
            );
        }

        return commands;
    }

    private static IEnumerable<string> GetSection(IEnumerable<string> lines, string heading) =>
        lines
            .SkipWhile(line => !string.Equals(line, heading, StringComparison.Ordinal))
            .Skip(1)
            .TakeWhile(line => !string.IsNullOrWhiteSpace(line));
}
