using System.CommandLine;
using Lunapack.Cli.Application;

namespace Lunapack.Cli.UnitTests.Application;

public sealed class UnknownOptionValidationTests
{
    /// <summary>
    /// Commands whose repeated argument may contain values that start with a dash.
    /// </summary>
    private static readonly string[] _repeatedArgumentExemptions =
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
        var commands = WalkCommandTree(root, [], [])
            .Where(entry =>
                entry.Command.Arguments.Any(argument => argument.Arity.MaximumNumberOfValues > 1)
            )
            .ToList();
        var paths = commands.ConvertAll(command => string.Join(' ', command.Path));

        await Assert.That(paths).Contains("install");
        await Assert.That(paths).Contains("update");
        await Assert.That(paths).Contains("uninstall");
        await Assert
            .That(_repeatedArgumentExemptions.Except(paths, StringComparer.Ordinal))
            .IsEmpty();
        foreach (var (path, _, _) in commands)
        {
            if (
                _repeatedArgumentExemptions.Contains(string.Join(' ', path), StringComparer.Ordinal)
            )
            {
                continue;
            }

            var parseResult = root.Parse([.. path, "value", "--bogus"]);

            await Assert
                .That(parseResult.Errors.Select(error => error.Message))
                .Contains("Unrecognized command or argument '--bogus'.")
                .Because(string.Join(' ', path));
        }
    }

    [Test]
    [Arguments("file", "-t")]
    [Arguments("directory", "--target")]
    [Arguments("glob", "--bogus=x")]
    [Arguments("file", "\u2013json")]
    public async Task PackAdd_WhenTemplateFormatIsAnOption_RejectsIt(string selector, string value)
    {
        using var workspace = new TestWorkspace();
        var root = workspace.Application.CreateCommandTree(workspace.Path);

        var result = root.Parse(["pack", "add", selector, "value", "--template-format", value]);
        var valid = root.Parse(["pack", "add", selector, "value", "--template-format", "json"]);

        await Assert
            .That(result.Errors.Select(error => error.Message))
            .Contains(message =>
                message.StartsWith(
                    "Option '--template-format' requires a value",
                    StringComparison.Ordinal
                ) && message.Contains(value, StringComparison.Ordinal)
            );
        await Assert.That(valid.Errors).IsEmpty();
    }

    [Test]
    public async Task CommandTree_WhenOptionTakesAValue_RejectsOptionsAsValuesUnlessExempt()
    {
        using var workspace = new TestWorkspace();
        var root = workspace.Application.CreateCommandTree(workspace.Path);
        foreach (var (path, command, options) in WalkCommandTree(root, [], []))
        {
            var commandName = string.Join(' ', path);
            var guardedCommand =
                commandName
                is "install"
                    or "update"
                    or "uninstall"
                    or "trust pack"
                    or "trust revoke pack";
            var names = options
                .SelectMany(option => option.Aliases.Append(option.Name))
                .Where(name => name.StartsWith('-'))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var positionals = command.Arguments.SelectMany(argument =>
                Enumerable.Repeat(
                    "value",
                    argument.Arity.MaximumNumberOfValues > 1
                        ? Math.Max(1, argument.Arity.MinimumNumberOfValues)
                        : argument.Arity.MinimumNumberOfValues
                )
            );
            string[] invocation = [.. path, .. positionals];

            foreach (var option in options.Where(TakesValue))
            {
                // Workspace paths may start with a dash. Log level is checked at bootstrap.
                var exemptGlobal =
                    root.Options.Contains(option) && option.Name is "--workspace" or "--log-level";
                var exempt = exemptGlobal || IsUnknownOptionValueExempt(commandName, option.Name);
                var numeric = option.ValueType == typeof(int) || option.ValueType == typeof(int?);
                // Keep checking known option names in the guard's scope, even for
                // globals or trust source names that are exempt from the unknown-value rule.
                if (guardedCommand || (!exempt && !numeric))
                {
                    foreach (var name in names)
                    {
                        await AssertOptionValueRejected(
                            root,
                            invocation,
                            commandName,
                            option,
                            name
                        );
                    }
                }

                if (exempt)
                {
                    continue;
                }

                const string unknownOption = "--bogus=x";
                if (numeric)
                {
                    await AssertNumericOptionValueRejected(
                        root,
                        invocation,
                        commandName,
                        option,
                        unknownOption
                    );
                    continue;
                }

                await AssertOptionValueRejected(
                    root,
                    invocation,
                    commandName,
                    option,
                    unknownOption
                );
            }
        }
    }

    // Boolean switches with an optional true/false assignment do not take arbitrary values.
    private static bool TakesValue(Option option) =>
        option.Arity.MaximumNumberOfValues > 0
        && (option.Arity.MinimumNumberOfValues > 0 || option.ValueType != typeof(bool));

    private static bool IsUnknownOptionValueExempt(string command, string option) =>
        (command, option) switch
        {
            // Trust uses configured source names, which may start with a dash.
            ("trust pack" or "trust revoke pack", "--source") => true,
            // These handlers check their output format before running.
            ("audit" or "discover" or "outdated" or "search" or "validate", "--format") => true,
            // Source/link setup, publishing, and SBOM generation have separate input rules;
            // paths, names, and patterns can be dash-prefixed.
            ("sources add git" or "sources add github", "--ref" or "--path") => true,
            ("sources add oci", "--path" or "--username") => true,
            (
                "links add",
                "--source"
                    or "--include"
                    or "--exclude"
                    or "--path"
                    or "--target"
                    or "--ref"
                    or "--strip-prefix"
            ) => true,
            ("publish" or "sbom", "--target") or ("sbom", "--output") => true,
            // Pack authoring keeps its existing manifest input rules, including
            // literal dash-prefixed text, paths, parameter values, and mappings.
            ("pack init", "--id" or "--version" or "--author" or "--license") => true,
            (
                "pack add hook script command"
                    or "pack add hook script file",
                "--description"
                    or "--condition"
            ) => true,
            ("pack add hook instruction", "--condition") => true,
            (
                "pack add source git"
                    or "pack add source github",
                "--ref"
                    or "--path"
                    or "--description"
                    or "--manifest"
            ) => true,
            (
                "pack add file"
                    or "pack add directory"
                    or "pack add glob",
                "--target"
                    or "--strategy"
                    or "--condition"
                    or "--source"
                    or "--exclude"
            ) => true,
            (
                "pack add reference"
                    or "pack set reference",
                "--parameter"
                    or "--condition"
                    or "--disable-hook"
                    or "--remap-directory"
                    or "--remap-file"
            ) => true,
            (
                "pack set parameter",
                "--value"
                    or "--required-when"
                    or "--default"
                    or "--display-name"
                    or "--description"
            ) => true,
            _ => false,
        };

    private static async Task AssertOptionValueRejected(
        RootCommand root,
        string[] invocation,
        string commandName,
        Option option,
        string value
    )
    {
        var result = root.Parse([.. invocation, option.Name, value]);
        // Directory options use another wording and explain the './' escape.
        await Assert
            .That(result.Errors.Select(error => error.Message))
            .Contains(message =>
                message.StartsWith($"Option '{option.Name}' requires a ", StringComparison.Ordinal)
                && message.Contains($"'{value}'", StringComparison.Ordinal)
            )
            .Because($"{commandName} {option.Name} {value}");
    }

    private static async Task AssertNumericOptionValueRejected(
        RootCommand root,
        string[] invocation,
        string commandName,
        Option option,
        string value
    )
    {
        // Numeric options reject option-like text during conversion.
        var result = root.Parse([.. invocation, option.Name, value]);
        await Assert
            .That(result.Errors.Select(error => error.Message))
            .Contains(message =>
                message.StartsWith(
                    $"Cannot parse argument '{value}' for option '{option.Name}'",
                    StringComparison.Ordinal
                )
            )
            .Because($"{commandName} {option.Name} {value}");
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

    private static IEnumerable<(string[] Path, Command Command, Option[] Options)> WalkCommandTree(
        Command command,
        string[] path,
        Option[] inheritedOptions
    )
    {
        yield return (path, command, [.. command.Options, .. inheritedOptions]);

        Option[] recursiveOptions =
        [
            .. command.Options.Where(option => option.Recursive),
            .. inheritedOptions,
        ];
        foreach (var subcommand in command.Subcommands)
        {
            foreach (
                var match in WalkCommandTree(
                    subcommand,
                    [.. path, subcommand.Name],
                    recursiveOptions
                )
            )
            {
                yield return match;
            }
        }
    }
}
