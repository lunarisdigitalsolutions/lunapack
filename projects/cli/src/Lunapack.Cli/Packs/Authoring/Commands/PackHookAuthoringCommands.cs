using System.CommandLine;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.Manifest;

namespace Lunapack.Cli.Packs.Authoring.Commands;

internal sealed class PackHookAuthoringCommands(PackAuthoringCommandContext context)
{
    public Command CreateAddCommand(string projectDirectory, Option<string?> workspaceOption) =>
        new("hook", "Add a lifecycle hook.")
        {
            CreateScriptCommand(projectDirectory, workspaceOption),
            CreateInstructionCommand(projectDirectory, workspaceOption),
        };

    public Command CreateRemoveCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var hookArgument = new Argument<string>("event");
        hookArgument.CompletionSources.Add(PackHookAuthoringRules.Names);
        var positionArgument = new Argument<int>("position");
        var command = new Command("hook", "Remove a positioned lifecycle hook.")
        {
            hookArgument,
            positionArgument,
        };
        command.SetAction(async parseResult =>
        {
            var hook = parseResult.GetValue(hookArgument);
            var position = parseResult.GetValue(positionArgument);
            if (hook is null || !PackHookAuthoringRules.IsSupported(hook))
            {
                return context.Console.Fail("A supported lifecycle hook event is required.");
            }

            var result = await context.UpdateManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest => PackHookAuthoringRules.Remove(manifest, hook, position)
            );
            return context.ReportMutation(
                result,
                $"Removed lifecycle hook '{hook}' position {position}."
            );
        });
        return command;
    }

    private Command CreateScriptCommand(string projectDirectory, Option<string?> workspaceOption) =>
        new("script", "Add a lifecycle script.")
        {
            CreateCommandScriptCommand(projectDirectory, workspaceOption),
            CreateFileScriptCommand(projectDirectory, workspaceOption),
        };

    private Command CreateCommandScriptCommand(
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var hookArgument = CreateHookArgument();
        var executableArgument = new Argument<string>("command");
        var argumentsArgument = new Argument<string[]>("arguments")
        {
            Arity = ArgumentArity.ZeroOrMore,
        };
        var descriptionOption = new Option<string?>("--description", "-d");
        var conditionOption = new Option<string?>("--condition", "-c")
        {
            Description = "Include the hook only when the parameter condition is true.",
        };
        var replaceOption = new Option<int?>("--replace")
        {
            Description = "One-based event position to replace.",
        };
        var command = new Command("command", "Add a command-form lifecycle script.")
        {
            hookArgument,
            executableArgument,
            argumentsArgument,
            descriptionOption,
            conditionOption,
            replaceOption,
        };
        command.SetAction(async parseResult =>
        {
            var hook = parseResult.GetValue(hookArgument);
            var executable = parseResult.GetValue(executableArgument);
            if (
                hook is null
                || !PackHookAuthoringRules.IsSupported(hook)
                || string.IsNullOrEmpty(executable)
            )
            {
                return context.Console.Fail("A supported hook and non-empty command are required.");
            }

            return await SetAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                hook,
                new PackManifest.PackHook
                {
                    Type = "script",
                    Command = executable,
                    Arguments = [.. parseResult.GetValue(argumentsArgument) ?? []],
                    Condition = parseResult.GetValue(conditionOption),
                    Description = parseResult.GetValue(descriptionOption),
                },
                parseResult.GetValue(replaceOption)
            );
        });
        return command;
    }

    private Command CreateFileScriptCommand(
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var hookArgument = CreateHookArgument();
        var fileArgument = new Argument<string>("file");
        var runnerArgument = new Argument<string>("runner");
        var argumentsArgument = new Argument<string[]>("arguments")
        {
            Arity = ArgumentArity.ZeroOrMore,
        };
        var descriptionOption = new Option<string?>("--description", "-d");
        var conditionOption = new Option<string?>("--condition", "-c")
        {
            Description = "Include the hook only when the parameter condition is true.",
        };
        var replaceOption = new Option<int?>("--replace")
        {
            Description = "One-based event position to replace.",
        };
        var command = new Command("file", "Add a file-form lifecycle script.")
        {
            hookArgument,
            fileArgument,
            runnerArgument,
            argumentsArgument,
            descriptionOption,
            conditionOption,
            replaceOption,
        };
        command.SetAction(async parseResult =>
        {
            var hook = parseResult.GetValue(hookArgument);
            var runner = parseResult.GetValue(runnerArgument);
            var workspace = context.ResolveWorkspace(
                parseResult,
                projectDirectory,
                workspaceOption
            );
            var file = ProjectPath.NormalizeProjectRelativePath(
                context.FileSystem,
                workspace,
                parseResult.GetValue(fileArgument) ?? string.Empty
            );
            if (
                hook is null
                || !PackHookAuthoringRules.IsSupported(hook)
                || string.IsNullOrEmpty(runner)
                || file.Value is not { } normalizedFile
            )
            {
                return context.Console.Fail(
                    file.Error ?? "A supported hook and runner are required."
                );
            }

            return await SetAsync(
                workspace,
                hook,
                new PackManifest.PackHook
                {
                    Type = "script",
                    File = normalizedFile,
                    Runner = runner,
                    Arguments = [.. parseResult.GetValue(argumentsArgument) ?? []],
                    Condition = parseResult.GetValue(conditionOption),
                    Description = parseResult.GetValue(descriptionOption),
                },
                parseResult.GetValue(replaceOption)
            );
        });
        return command;
    }

    private Command CreateInstructionCommand(
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var hookArgument = CreateHookArgument();
        var fileArgument = new Argument<string>("file");
        var templatingOption = new Option<bool>("--templating")
        {
            Description = "Render instruction content with Scriban.",
        };
        var conditionOption = new Option<string?>("--condition", "-c")
        {
            Description = "Include the hook only when the parameter condition is true.",
        };
        var replaceOption = new Option<int?>("--replace")
        {
            Description = "One-based event position to replace.",
        };
        var command = new Command("instruction", "Add an instruction lifecycle hook.")
        {
            hookArgument,
            fileArgument,
            templatingOption,
            conditionOption,
            replaceOption,
        };
        command.SetAction(async parseResult =>
        {
            var hook = parseResult.GetValue(hookArgument);
            var workspace = context.ResolveWorkspace(
                parseResult,
                projectDirectory,
                workspaceOption
            );
            var file = ProjectPath.NormalizeProjectRelativePath(
                context.FileSystem,
                workspace,
                parseResult.GetValue(fileArgument) ?? string.Empty
            );
            if (
                hook is null
                || !PackHookAuthoringRules.IsSupported(hook)
                || file.Value is not { } normalizedFile
            )
            {
                return context.Console.Fail(
                    file.Error ?? "A supported hook and instruction file are required."
                );
            }

            return await SetAsync(
                workspace,
                hook,
                new PackManifest.PackHook
                {
                    Type = "instruction",
                    File = normalizedFile,
                    Condition = parseResult.GetValue(conditionOption),
                    Templating = parseResult.GetValue(templatingOption),
                },
                parseResult.GetValue(replaceOption)
            );
        });
        return command;
    }

    private async Task<int> SetAsync(
        string workspace,
        string hook,
        PackManifest.PackHook declaration,
        int? replacePosition
    )
    {
        var result = await context.UpdateManifestAsync(
            workspace,
            manifest =>
            {
                manifest.Hooks ??= new PackManifest.PackHooks();
                var declarations = PackHookAuthoringRules.Get(manifest.Hooks, hook);
                if (declarations is null)
                {
                    declarations = [];
                    PackHookAuthoringRules.Set(manifest.Hooks, hook, declarations);
                }

                if (replacePosition is not { } position)
                {
                    declarations.Add(declaration);
                    return null;
                }

                if (position <= 0 || position > declarations.Count)
                {
                    return $"Lifecycle hook position '{position}' does not exist in '{hook}'.";
                }

                declarations[position - 1] = declaration;
                return null;
            }
        );
        return context.ReportMutation(result, $"Set lifecycle hook '{hook}'.");
    }

    private static Argument<string> CreateHookArgument()
    {
        var argument = new Argument<string>("event");
        argument.CompletionSources.Add(PackHookAuthoringRules.Names);
        return argument;
    }
}
