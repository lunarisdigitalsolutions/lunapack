using System.CommandLine;
using Lunapack.Cli.Application;

namespace Lunapack.Cli.UnitTests.Application;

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
    [Arguments("--target", "--known")]
    [Arguments("--target", "-k")]
    [Arguments("-t", "-kt")]
    [Arguments("-t", "--target")]
    [Arguments("-t", "--shared")]
    [Arguments("--shared", "--known")]
    public async Task RejectOptionsAsValues_WhenValueIsAnOption_ReportsParseError(
        string option,
        string value
    )
    {
        var parseResult = CreateNestedCommand().Parse(["child", "pack", $"{option}={value}"]);

        var name = string.Equals(option, "-t", StringComparison.Ordinal) ? "--target" : option;
        await Assert
            .That(parseResult.Errors.Select(error => error.Message))
            .IsEquivalentTo([$"Option '{name}' requires a value, but found option '{value}'."]);
    }

    [Test]
    [Arguments("-directory")]
    [Arguments("./--known")]
    [Arguments("--other")]
    [Arguments("--root-only")]
    [Arguments("name=--known")]
    public async Task RejectOptionsAsValues_WhenValueIsNoOption_AcceptsIt(string value)
    {
        var parseResult = CreateNestedCommand().Parse(["child", "pack", "--target", value]);

        await Assert.That(parseResult.Errors).IsEmpty();
        await Assert.That(parseResult.GetValue<string>("--target")).IsEqualTo(value);
    }

    [Test]
    [Arguments("--known")]
    [Arguments("--other")]
    [Arguments("-kt")]
    [Arguments("-1")]
    [Arguments("-")]
    [Arguments("\u2013known")]
    [Arguments("\u2212k")]
    public async Task RejectOptionsAsValues_WhenDirectoryStartsWithDash_ExplainsTheEscape(
        string value
    )
    {
        var root = CreateRootCommandWithCheckedValues();

        var rejected = root.Parse([$"--directory={value}"]);
        var escaped = root.Parse(["--directory", $"./{value}"]);

        await Assert
            .That(rejected.Errors.Select(error => error.Message))
            .IsEquivalentTo([
                $"Option '--directory' requires a directory, but found '{value}'. To use a directory with that name, write './{value}'.",
            ]);
        await Assert.That(escaped.Errors).IsEmpty();
    }

    [Test]
    [Arguments("--other")]
    [Arguments("--other=value")]
    [Arguments("\u2014other")]
    public async Task RejectOptionsAsValues_WhenDashlessValueStartsWithDash_ReportsParseError(
        string value
    )
    {
        var root = CreateRootCommandWithCheckedValues();

        var rejected = root.Parse(["--name", value]);
        var accepted = root.Parse(["--name", $"key={value}"]);

        await Assert
            .That(rejected.Errors.Select(error => error.Message))
            .IsEquivalentTo([$"Option '--name' requires a value, but found '{value}'."]);
        await Assert.That(accepted.Errors).IsEmpty();
    }

    [Test]
    public async Task Commands_WhenArgumentAcceptsSeveralValues_RejectUnknownOptions()
    {
        using var workspace = new TestWorkspace();
        var root = workspace.Application.CreateCommandTree(workspace.Path);
        var commands = FindCommandsWithRepeatedArgument(root, []).ToList();
        var paths = commands.ConvertAll(command => string.Join(' ', command.Path));

        await Assert.That(paths).Contains("install");
        await Assert.That(paths).Contains("update");
        await Assert.That(paths).Contains("uninstall");
        await Assert.That(_exemptCommands.Except(paths, StringComparer.Ordinal)).IsEmpty();
        foreach (var (path, _) in commands.Where(command => !IsExempt(command.Path)))
        {
            var parseResult = root.Parse([.. path, "value", "--bogus"]);

            await Assert
                .That(parseResult.Errors.Select(error => error.Message))
                .Contains("Unrecognized command or argument '--bogus'.")
                .Because(string.Join(' ', path));
        }
    }

    [Test]
    public async Task Commands_WhenArgumentAcceptsSeveralValues_RejectOptionsAsOptionValues()
    {
        using var workspace = new TestWorkspace();
        var root = workspace.Application.CreateCommandTree(workspace.Path);
        var checkedOptions = new List<string>();
        var commands = FindCommandsWithRepeatedArgument(root, [])
            .Where(command => !IsExempt(command.Path));
        foreach (var (path, command) in commands)
        {
            var options = OptionsInScope(root, path);
            var names = options
                .SelectMany(option => option.Aliases.Append(option.Name))
                .Where(name => name.StartsWith('-'))
                .ToList();
            foreach (var option in options.Where(option => option.Arity.MinimumNumberOfValues > 0))
            {
                checkedOptions.Add($"{string.Join(' ', path)} {option.Name}");
                foreach (var name in names)
                {
                    var parseResult = root.Parse([.. path, "value", option.Name, name]);

                    // Directory options use another wording and explain the './' escape.
                    await Assert
                        .That(parseResult.Errors.Select(error => error.Message))
                        .Contains(message =>
                            message.StartsWith(
                                $"Option '{option.Name}' requires a ",
                                StringComparison.Ordinal
                            ) && message.Contains($"'{name}'", StringComparison.Ordinal)
                        )
                        .Because(string.Join(' ', path));
                }

                // Workspace and log level are resolved before the command tree is parsed.
                // Trust source names are arbitrary configured names, including dash-prefixed ones.
                if (
                    string.Equals(option.Name, "--workspace", StringComparison.Ordinal)
                    || string.Equals(option.Name, "--log-level", StringComparison.Ordinal)
                    || (
                        string.Join(' ', path).StartsWith("trust ", StringComparison.Ordinal)
                        && string.Equals(option.Name, "--source", StringComparison.Ordinal)
                    )
                )
                {
                    continue;
                }

                var unknown = root.Parse([.. path, "value", option.Name, "--bogus=x"]);
                await Assert
                    .That(unknown.Errors.Select(error => error.Message))
                    .Contains(message =>
                        message.StartsWith(
                            $"Option '{option.Name}' requires a ",
                            StringComparison.Ordinal
                        ) && message.Contains("'--bogus=x'", StringComparison.Ordinal)
                    )
                    .Because($"{string.Join(' ', path)} {option.Name}");
            }
        }

        await Assert.That(checkedOptions).Contains("install --destination");
        await Assert.That(checkedOptions).Contains("update --parameter");
        await Assert.That(checkedOptions).Contains("uninstall --skip-variable");
        // Shows that recursive options are covered in the parse tree. Users never see this error,
        // because the CLI resolves --workspace before it parses the command.
        await Assert.That(checkedOptions).Contains("uninstall --workspace");
        await Assert.That(checkedOptions).Contains("trust pack --source");
        await Assert.That(checkedOptions).Contains("install --remap-file");
        await Assert.That(checkedOptions).Contains("update --remap-directory");
    }

    private static Option[] OptionsInScope(Command root, string[] path)
    {
        var ancestors = new List<Command>();
        var command = root;
        foreach (var segment in path)
        {
            ancestors.Add(command);
            command = command.Subcommands.Single(child =>
                string.Equals(child.Name, segment, StringComparison.Ordinal)
            );
        }

        return
        [
            .. command.Options,
            .. ancestors.SelectMany(parent => parent.Options.Where(option => option.Recursive)),
        ];
    }

    private static RootCommand CreateRootCommand()
    {
        var argument = new Argument<string[]>("reference") { Arity = ArgumentArity.OneOrMore };
        argument.RejectUnknownOptions();
        return new RootCommand { argument, new Option<bool>("--known") };
    }

    private static RootCommand CreateRootCommandWithCheckedValues()
    {
        var directory = new Option<string>("--directory", "-t");
        var name = new Option<string>("--name");
        var root = new RootCommand { directory, name, new Option<bool>("--known", "-k") };
        root.RejectOptionsAsValues(directoryOption: directory, name);
        return root;
    }

    private static RootCommand CreateNestedCommand()
    {
        var child = new Command("child")
        {
            new Argument<string[]>("reference") { Arity = ArgumentArity.OneOrMore },
        };
        child.RejectOptionsAsValues();
        // Options added after the call are covered too.
        child.Options.Add(new Option<string>("--target", "-t"));
        child.Options.Add(new Option<bool>("--known", "-k"));
        return new RootCommand
        {
            child,
            new Option<string>("--shared") { Recursive = true },
            new Option<bool>("--root-only"),
        };
    }

    private static bool IsExempt(string[] path) =>
        _exemptCommands.Contains(string.Join(' ', path), StringComparer.Ordinal);

    private static IEnumerable<(string[] Path, Command Command)> FindCommandsWithRepeatedArgument(
        Command command,
        string[] path
    )
    {
        if (command.Arguments.Any(argument => argument.Arity.MaximumNumberOfValues > 1))
        {
            yield return (path, command);
        }

        foreach (var subcommand in command.Subcommands)
        {
            foreach (
                var match in FindCommandsWithRepeatedArgument(
                    subcommand,
                    [.. path, subcommand.Name]
                )
            )
            {
                yield return match;
            }
        }
    }
}
