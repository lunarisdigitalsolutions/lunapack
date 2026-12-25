using System.CommandLine;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Links;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs.Commands;

internal sealed class UninstallPackCommandHandler(
    IFileSystem fileSystem,
    PackLifecycleService packLifecycleService,
    LinkCommandDispatcher linkCommandDispatcher,
    CliCompletionProvider completionProvider,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    NextStepAdvisor nextStepAdvisor,
    NextStepRenderer nextStepRenderer,
    WorkflowPrerequisiteGuard prerequisiteGuard,
    CliConsole console
)
{
    public Command CreateCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var packReferenceArgument = new Argument<string[]>("pack-reference")
        {
            Arity = ArgumentArity.OneOrMore,
            Description = "Pack IDs, optionally followed by @version.",
            HelpName = "pack-reference",
        };
        packReferenceArgument.RejectInvalidPackReferences();
        packReferenceArgument.CompletionSources.Add(completionProvider.GetInstalledReferences);
        var dryRunOption = new Option<bool>("--dry-run", "-D")
        {
            Description = "Plan the removal without modifying files or state.",
        };
        var parameterOption = new Option<string[]>("--parameter", "-p")
        {
            Description = "Lifecycle template parameter in <name>=<value> form.",
        };
        var noVariablesOption = new Option<bool>("--no-variables", "-nv")
        {
            Description = "Do not bind matching project variables for lifecycle hooks.",
        };
        var skipVariableOption = new Option<string[]>("--skip-variable", "-sv")
        {
            Description = "Project variable name to skip during lifecycle hook binding.",
        };
        skipVariableOption.CompletionSources.Add(completionProvider.GetConfiguredVariableNames);
        var scriptsOption = new Option<string?>("--scripts")
        {
            Description =
                "Lifecycle script mode: prompt, run, or skip. Authorized hooks warn on inherited environment names and have per-hook timeouts.",
        };
        scriptsOption.CompletionSources.Add("prompt", "run", "skip");
        var skipInstructionsOption = new Option<bool>("--skip-instructions")
        {
            Description = "Skip lifecycle instructions.",
        };
        var command = new Command("uninstall", "Remove an installed pack.")
        {
            packReferenceArgument,
            dryRunOption,
            parameterOption,
            noVariablesOption,
            skipVariableOption,
            scriptsOption,
            skipInstructionsOption,
        };
        command.RejectOptionsAsValues(
            directoryOption: null,
            parameterOption,
            skipVariableOption,
            scriptsOption
        );
        var options = (
            PackReferences: packReferenceArgument,
            DryRun: dryRunOption,
            Parameters: parameterOption,
            NoVariables: noVariablesOption,
            SkippedVariables: skipVariableOption,
            Scripts: scriptsOption,
            SkipInstructions: skipInstructionsOption
        );
        command.SetPlanAction(
            packReferenceArgument,
            dryRunOption,
            [],
            console,
            (parseResult, json, cancellationToken) =>
                ExecuteAsync(
                    projectDirectory,
                    workspaceOption,
                    parseResult,
                    options,
                    json,
                    cancellationToken
                )
        );

        return command;
    }

    private async Task<int> ExecuteAsync(
        string projectDirectory,
        Option<string?> workspaceOption,
        ParseResult parseResult,
        (
            Argument<string[]> PackReferences,
            Option<bool> DryRun,
            Option<string[]> Parameters,
            Option<bool> NoVariables,
            Option<string[]> SkippedVariables,
            Option<string?> Scripts,
            Option<bool> SkipInstructions
        ) options,
        PackPlanJsonOutput? json,
        CancellationToken cancellationToken
    )
    {
        var packReferenceValues = parseResult.GetValue(options.PackReferences) ?? [];
        if (packReferenceValues.Length == 0)
        {
            return console.Fail("A pack ID is required.");
        }

        var workspaceDirectory = workspaceDirectoryResolver.Resolve(
            projectDirectory,
            parseResult.GetValue(workspaceOption)
        );
        var prerequisiteFailure = await prerequisiteGuard.RequireWorkspaceAsync(workspaceDirectory);
        if (prerequisiteFailure is not null)
        {
            return prerequisiteFailure.Value;
        }

        var scriptMode = ScriptExecutionMode.Parse(
            parseResult.GetValue(options.Scripts) ?? ScriptExecutionMode.Prompt.Value
        );
        if (scriptMode.Value is not { } parsedScriptMode)
        {
            return console.Fail(scriptMode.Error);
        }

        var dryRun = parseResult.GetValue(options.DryRun);
        var links = await linkCommandDispatcher.FindInstalledLinksAsync(
            workspaceDirectory,
            packReferenceValues
        );
        if (
            LinkCommandDispatcher.FindPackOnlyOptionError(links, "uninstalls", dryRun) is
            { } linkOptionError
        )
        {
            return console.Fail(linkOptionError);
        }

        foreach (var packReferenceValue in packReferenceValues)
        {
            var hookRequest = PackInstallationRequest.Create(
                fileSystem,
                workspaceDirectory,
                packReferenceValue,
                null,
                false,
                parseResult.GetValue(options.Parameters) ?? [],
                parseResult.GetValue(options.NoVariables),
                parseResult.GetValue(options.SkippedVariables) ?? [],
                scriptMode: parsedScriptMode,
                skipInstructions: parseResult.GetValue(options.SkipInstructions)
            );
            if (hookRequest.Value is not { } request)
            {
                return console.Fail(hookRequest.Error);
            }

            var exitCode = dryRun
                ? await PreviewUninstallAsync(workspaceDirectory, request, json)
                : await UninstallAsync(workspaceDirectory, request, cancellationToken);
            if (exitCode != 0)
            {
                return exitCode;
            }
        }

        if (!dryRun)
        {
            await RenderGuidanceAsync(workspaceDirectory);
        }

        return 0;
    }

    private async Task<int> PreviewUninstallAsync(
        string workspaceDirectory,
        PackInstallationRequest hookRequest,
        PackPlanJsonOutput? json
    )
    {
        var plannedUninstall = await packLifecycleService.DryRunUninstallAsync(
            workspaceDirectory,
            hookRequest with
            {
                Trace = json?.Trace,
            }
        );
        var jsonExitCode = json?.Write(
            PackPlanJsonMapper.MapUninstall(
                json.Trace,
                hookRequest.PackReference,
                plannedUninstall.Value,
                plannedUninstall.IsSuccess ? null : new PackPlanFailure(plannedUninstall.Rejection)
            )
        );
        if (plannedUninstall.Value is not { } plan)
        {
            return console.Fail(plannedUninstall.Error);
        }

        if (jsonExitCode is not null)
        {
            return jsonExitCode.Value;
        }

        foreach (var line in PackDryRunFormatter.FormatUninstall(plan))
        {
            console.MarkupInfo(line);
        }

        return 0;
    }

    private async Task<int> UninstallAsync(
        string workspaceDirectory,
        PackInstallationRequest hookRequest,
        CancellationToken cancellationToken
    )
    {
        var packReferenceValue = hookRequest.PackReference.Version is { } version
            ? $"{hookRequest.PackReference.Id}@{version}"
            : hookRequest.PackReference.Id;
        var linkExitCode = await linkCommandDispatcher.TryUninstallAsync(
            workspaceDirectory,
            packReferenceValue
        );
        if (linkExitCode is not null)
        {
            return linkExitCode.Value;
        }

        var packReference = PackReference.Parse(packReferenceValue);
        if (packReference.Value is not { } reference)
        {
            return console.Fail(packReference.Error);
        }

        TimeSpan? managedFileChangesDuration = null;
        var exitCode = await console.RunWithStatusAsync($"Uninstalling {reference.Id}...", () =>
            packLifecycleService.UninstallAsync(
                workspaceDirectory,
                hookRequest,
                duration => managedFileChangesDuration = duration,
                cancellationToken
            )
        );
        if (exitCode != 0)
        {
            return exitCode;
        }

        console.Info(string.Empty);
        console.Success(
            $"Uninstalled '{reference.Id}' in {CliDuration.Format(managedFileChangesDuration ?? TimeSpan.Zero)}"
        );
        return 0;
    }

    private async Task RenderGuidanceAsync(string workspaceDirectory)
    {
        var workspace = await nextStepAdvisor.InspectWorkspaceAsync(workspaceDirectory);
        if (workspace.Value is not { } guidance)
        {
            return;
        }

        if (guidance.InstalledPackCount == 0)
        {
            console.Info(string.Empty);
            console.Info("No packs are currently installed.");
        }

        nextStepRenderer.Render(
            nextStepAdvisor.Recommend(
                guidance.InstalledPackCount == 0
                    ? NextStepContext.NoPacksRemain
                    : NextStepContext.PacksRemain
            ),
            "Suggested commands:"
        );
    }
}
