using System.CommandLine;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Links;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs.Commands;

internal sealed class InstallPackCommandHandler(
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
        var packReferenceArgument = CreatePackReferenceArgument(completionProvider);
        var destinationOption = CreateDestinationOption();
        var remapDirectoryOption = CreateRemapDirectoryOption();
        var remapFileOption = CreateRemapFileOption();
        var saveRemapOption = CreateSaveRemapOption();
        var adoptExistingOption = CreateAdoptExistingOption();
        var dryRunOption = CreateDryRunOption();
        var noFileChangeOutputOption = CreateNoFileChangeOutputOption();
        var acceptSourcesOption = CreateAcceptSourcesOption();
        var parameterOption = CreateParameterOption();
        var promptParametersOption = CreatePromptParametersOption();
        var skipParametersOption = CreateSkipParametersOption();
        var noVariablesOption = CreateNoVariablesOption();
        var skipVariableOption = CreateSkipVariableOption(completionProvider);
        var scriptsOption = CreateScriptsOption();
        var skipInstructionsOption = CreateSkipInstructionsOption();
        var allowHiddenCharactersOption = CreateAllowHiddenCharactersOption();
        var command = new Command("install", "Install a pack.")
        {
            packReferenceArgument,
            destinationOption,
            remapDirectoryOption,
            remapFileOption,
            saveRemapOption,
            adoptExistingOption,
            dryRunOption,
            noFileChangeOutputOption,
            acceptSourcesOption,
            parameterOption,
            promptParametersOption,
            skipParametersOption,
            noVariablesOption,
            skipVariableOption,
            scriptsOption,
            skipInstructionsOption,
            allowHiddenCharactersOption,
        };
        command.RejectOptionsAsValues(
            directoryOption: destinationOption,
            parameterOption,
            skipVariableOption,
            scriptsOption
        );
        command.SetPlanAction(
            packReferenceArgument,
            dryRunOption,
            [promptParametersOption],
            console,
            (parseResult, json, cancellationToken) =>
                ExecuteCommandAsync(
                    projectDirectory,
                    workspaceOption,
                    parseResult,
                    packReferenceArgument,
                    destinationOption,
                    remapDirectoryOption,
                    remapFileOption,
                    saveRemapOption,
                    adoptExistingOption,
                    dryRunOption,
                    noFileChangeOutputOption,
                    acceptSourcesOption,
                    parameterOption,
                    promptParametersOption,
                    skipParametersOption,
                    noVariablesOption,
                    skipVariableOption,
                    scriptsOption,
                    skipInstructionsOption,
                    allowHiddenCharactersOption,
                    json,
                    cancellationToken
                )
        );

        return command;
    }

    private async Task<int> ExecuteCommandAsync(
        string projectDirectory,
        Option<string?> workspaceOption,
        ParseResult parseResult,
        Argument<string[]> packReferenceArgument,
        Option<string?> destinationOption,
        Option<string[]> remapDirectoryOption,
        Option<string[]> remapFileOption,
        Option<bool> saveRemapOption,
        Option<bool> adoptExistingOption,
        Option<bool> dryRunOption,
        Option<bool> noFileChangeOutputOption,
        Option<bool> acceptSourcesOption,
        Option<string[]> parameterOption,
        Option<bool> promptParametersOption,
        Option<bool> skipParametersOption,
        Option<bool> noVariablesOption,
        Option<string[]> skipVariableOption,
        Option<string?> scriptsOption,
        Option<bool> skipInstructionsOption,
        Option<bool> allowHiddenCharactersOption,
        PackPlanJsonOutput? json,
        CancellationToken cancellationToken
    )
    {
        var packReferences = parseResult.GetValue(packReferenceArgument) ?? [];
        if (packReferences.Length == 0)
        {
            return console.Fail("A pack ID is required.");
        }

        var scriptMode = ScriptExecutionMode.Parse(
            parseResult.GetValue(scriptsOption) ?? ScriptExecutionMode.Prompt.Value
        );
        if (scriptMode.Value is not { } parsedScriptMode)
        {
            return console.Fail(scriptMode.Error);
        }

        var dryRun = parseResult.GetValue(dryRunOption);
        var promptParameters = parseResult.GetValue(promptParametersOption);
        var skipParameters = parseResult.GetValue(skipParametersOption);
        if (
            GetParameterPromptOptionError(dryRun, promptParameters, skipParameters) is
            { } parameterPromptOptionError
        )
        {
            return console.Fail(parameterPromptOptionError);
        }

        var workspaceDirectory = workspaceDirectoryResolver.Resolve(
            projectDirectory,
            parseResult.GetValue(workspaceOption)
        );
        var validationFailure = await ValidateRequestAsync(
            workspaceDirectory,
            packReferences,
            dryRun,
            parseResult.GetValue(destinationOption),
            parseResult.GetValue(remapDirectoryOption) ?? [],
            parseResult.GetValue(remapFileOption) ?? [],
            parseResult.GetValue(parameterOption) ?? [],
            parseResult.GetValue(noVariablesOption),
            parseResult.GetValue(skipVariableOption) ?? []
        );
        if (validationFailure is not null)
        {
            return validationFailure.Value;
        }

        foreach (var packReference in packReferences)
        {
            var exitCode = await InstallAsync(
                workspaceDirectory,
                packReference,
                parseResult.GetValue(destinationOption),
                parseResult.GetValue(remapDirectoryOption) ?? [],
                parseResult.GetValue(remapFileOption) ?? [],
                parseResult.GetValue(saveRemapOption),
                parseResult.GetValue(adoptExistingOption),
                parseResult.GetValue(parameterOption) ?? [],
                promptParameters || (dryRun && !skipParameters),
                parseResult.GetValue(noVariablesOption),
                parseResult.GetValue(skipVariableOption) ?? [],
                parsedScriptMode,
                parseResult.GetValue(skipInstructionsOption),
                dryRun,
                parseResult.GetValue(noFileChangeOutputOption),
                parseResult.GetValue(acceptSourcesOption),
                parseResult.GetValue(allowHiddenCharactersOption),
                skipInstalledRoots: packReferences.Length > 1,
                json,
                cancellationToken
            );
            if (exitCode != 0)
            {
                return exitCode;
            }
        }

        return 0;
    }

    private static Argument<string[]> CreatePackReferenceArgument(
        CliCompletionProvider completionProvider
    )
    {
        var argument = new Argument<string[]>("pack-reference")
        {
            Arity = ArgumentArity.OneOrMore,
            Description = "Pack IDs, optionally followed by @version.",
            HelpName = "pack-reference",
        };
        argument.RejectInvalidPackReferences();
        argument.CompletionSources.Add(completionProvider.GetInstallReferences);
        return argument;
    }

    private static Option<string?> CreateDestinationOption() =>
        new("--destination", "-d")
        {
            Description = "Directory where the requested pack's files are installed.",
        };

    private static Option<string[]> CreateRemapDirectoryOption() =>
        new("--remap-directory")
        {
            Description = "Remap a declared target directory with <source>=<target>.",
        };

    private static Option<string[]> CreateRemapFileOption() =>
        new("--remap-file")
        {
            Description = "Remap a declared target file with <source>=<target>.",
        };

    private static Option<bool> CreateSaveRemapOption() =>
        new("--save-remap") { Description = "Save provided target remappings to lunapack.yml." };

    private static Option<bool> CreateAdoptExistingOption() =>
        new("--adopt-existing", "-a")
        {
            Description = "Adopt matching existing files for the requested pack.",
        };

    private static Option<bool> CreateDryRunOption() =>
        new("--dry-run", "-D")
        {
            Description = "Plan the installation without modifying files or state.",
        };

    private static Option<bool> CreateNoFileChangeOutputOption() =>
        new("--no-file-change-output")
        {
            Description = "Do not list managed-file changes after installation.",
        };

    private static Option<bool> CreateAcceptSourcesOption() =>
        new("--accept-sources")
        {
            Description = "Approve conflict-free external source additions.",
        };

    private static Option<string[]> CreateParameterOption() =>
        new("--parameter", "-p") { Description = "Template parameter in <name>=<value> form." };

    private static Option<bool> CreatePromptParametersOption() =>
        new("--prompt-parameters")
        {
            Description = "Prompt for every configurable pack parameter.",
        };

    private static Option<bool> CreateSkipParametersOption() =>
        new("--skip-parameters")
        {
            Description = "Do not prompt for pack parameters during a dry run.",
        };

    private static Option<bool> CreateNoVariablesOption() =>
        new("--no-variables", "-nv") { Description = "Do not bind matching project variables." };

    private static Option<string[]> CreateSkipVariableOption(
        CliCompletionProvider completionProvider
    )
    {
        var option = new Option<string[]>("--skip-variable", "-sv")
        {
            Description = "Project variable name to skip during parameter binding.",
        };
        option.CompletionSources.Add(completionProvider.GetConfiguredVariableNames);
        return option;
    }

    private static Option<string?> CreateScriptsOption()
    {
        var option = new Option<string?>("--scripts")
        {
            Description =
                "Lifecycle script mode: prompt, run, or skip. Authorized hooks warn on inherited environment names and have per-hook timeouts.",
        };
        option.CompletionSources.Add("prompt", "run", "skip");
        return option;
    }

    private static Option<bool> CreateSkipInstructionsOption() =>
        new("--skip-instructions") { Description = "Skip lifecycle instructions." };

    private static Option<bool> CreateAllowHiddenCharactersOption() =>
        new("--allow-hidden-characters")
        {
            Description = "Continue after reviewing high-confidence hidden Unicode findings.",
        };

    /// <summary>
    /// Reports missing sources and invalid options before any reference is processed. Links ignore
    /// most pack-only options, so rules about their combination or meaning apply only when a pack
    /// is requested.
    /// </summary>
    private async Task<int?> ValidateRequestAsync(
        string workspaceDirectory,
        string[] packReferences,
        bool dryRun,
        string? destination,
        string[] directoryRemappings,
        string[] fileRemappings,
        string[] parameters,
        bool noVariables,
        string[] skippedVariables
    )
    {
        var prerequisiteFailure = await prerequisiteGuard.RequireSourcesAsync(workspaceDirectory);
        if (prerequisiteFailure is not null)
        {
            return prerequisiteFailure.Value;
        }

        var links = await linkCommandDispatcher.FindConfiguredLinksAsync(
            workspaceDirectory,
            packReferences
        );
        if (
            LinkCommandDispatcher.FindPackOnlyOptionError(links, "installs", dryRun) is
            { } linkOptionError
        )
        {
            return console.Fail(linkOptionError);
        }

        var requestedPack = packReferences.Except(links, StringComparer.Ordinal).FirstOrDefault();
        var inputError = requestedPack is null
            ? PackInstallationRequest.FindInputError(
                parameters,
                noVariables: false,
                skippedVariables
            )
            : PackInstallationRequest
                .Create(
                    fileSystem,
                    workspaceDirectory,
                    requestedPack,
                    destination,
                    adoptExisting: false,
                    parameters,
                    noVariables,
                    skippedVariables,
                    directoryRemappings,
                    fileRemappings
                )
                .Error;
        return inputError is null ? null : console.Fail(inputError);
    }

    private async Task<int> InstallAsync(
        string workspaceDirectory,
        string packReference,
        string? destination,
        string[] directoryRemappings,
        string[] fileRemappings,
        bool saveRemapping,
        bool adoptExisting,
        string[] parameters,
        bool promptParameters,
        bool noVariables,
        string[] skippedVariables,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool dryRun,
        bool noFileChangeOutput,
        bool acceptSources,
        bool allowHiddenCharacters,
        bool skipInstalledRoots,
        PackPlanJsonOutput? json,
        CancellationToken cancellationToken
    )
    {
        var remapping = CreateTargetRemapping(
            workspaceDirectory,
            directoryRemappings,
            fileRemappings,
            saveRemapping
        );
        if (remapping.Value is not { } targetRemapping)
        {
            return console.Fail(remapping.Error);
        }

        var linkExitCode = await linkCommandDispatcher.TryInstallAsync(
            workspaceDirectory,
            packReference,
            adoptExisting,
            targetRemapping,
            saveRemapping
        );
        if (linkExitCode is not null)
        {
            return linkExitCode.Value;
        }

        return await PrepareAndInstallPackAsync(
            workspaceDirectory,
            packReference,
            destination,
            directoryRemappings,
            fileRemappings,
            saveRemapping,
            adoptExisting,
            parameters,
            promptParameters,
            noVariables,
            skippedVariables,
            scriptMode,
            skipInstructions,
            dryRun,
            noFileChangeOutput,
            acceptSources,
            allowHiddenCharacters,
            skipInstalledRoots,
            json,
            cancellationToken
        );
    }

    private ManifestOperationResult<ManagedFileTargetRemapping> CreateTargetRemapping(
        string workspaceDirectory,
        string[] directoryRemappings,
        string[] fileRemappings,
        bool saveRemapping
    )
    {
        var remapping = ManagedFileTargetRemapping.Create(
            fileSystem,
            workspaceDirectory,
            directoryRemappings,
            fileRemappings
        );
        if (remapping.Value is not { } targetRemapping)
        {
            return remapping;
        }

        if (saveRemapping && !targetRemapping.HasMappings)
        {
            return ManifestOperationResult<ManagedFileTargetRemapping>.Failure(
                "--save-remap requires --remap-directory or --remap-file."
            );
        }

        return remapping;
    }

    private async Task<int> PrepareAndInstallPackAsync(
        string workspaceDirectory,
        string packReference,
        string? destination,
        string[] directoryRemappings,
        string[] fileRemappings,
        bool saveRemapping,
        bool adoptExisting,
        string[] parameters,
        bool promptParameters,
        bool noVariables,
        string[] skippedVariables,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool dryRun,
        bool noFileChangeOutput,
        bool acceptSources,
        bool allowHiddenCharacters,
        bool skipInstalledRoots,
        PackPlanJsonOutput? json,
        CancellationToken cancellationToken
    )
    {
        var installationRequest = CreateInstallationRequest(
            workspaceDirectory,
            packReference,
            destination,
            directoryRemappings,
            fileRemappings,
            adoptExisting,
            parameters,
            noVariables,
            skippedVariables,
            scriptMode,
            skipInstructions,
            saveRemapping
        );
        if (installationRequest.Value is not { } request)
        {
            return console.Fail(installationRequest.Error);
        }

        request = request with
        {
            AcceptSources = acceptSources,
            AllowHiddenCharacters = allowHiddenCharacters,
            Trace = json?.Trace,
        };
        return await RunPreparedInstallAsync(
            workspaceDirectory,
            request,
            dryRun,
            noFileChangeOutput,
            skipInstalledRoots,
            promptParameters,
            json,
            cancellationToken
        );
    }

    private static string? GetParameterPromptOptionError(
        bool dryRun,
        bool promptParameters,
        bool skipParameters
    ) =>
        skipParameters && !dryRun ? "The --skip-parameters option is only available with --dry-run."
        : skipParameters && promptParameters
            ? "The --skip-parameters and --prompt-parameters options are mutually exclusive."
        : null;

    private async Task<int> RunPreparedInstallAsync(
        string workspaceDirectory,
        PackInstallationRequest request,
        bool dryRun,
        bool noFileChangeOutput,
        bool skipInstalledRoots,
        bool promptParameters,
        PackPlanJsonOutput? json,
        CancellationToken cancellationToken
    )
    {
        var skippedInstall = await WarnWhenRootAlreadyInstalledAsync(
            workspaceDirectory,
            request.PackReference,
            skipInstalledRoots
        );
        if (skippedInstall is not null)
        {
            return skippedInstall.Value;
        }

        var promptedParameters = await packLifecycleService.PromptInstallParametersAsync(
            workspaceDirectory,
            request,
            promptParameters,
            PromptForParameters
        );
        if (promptedParameters.Value is not { } parameters)
        {
            var exitCode = console.Fail(promptedParameters.Error);
            if (
                promptedParameters.ErrorKind
                is ManifestOperationErrorKind.PackNotFound
                    or ManifestOperationErrorKind.PackNotDirectlyInstallable
            )
            {
                nextStepRenderer.Render(
                    nextStepAdvisor.Recommend(
                        NextStepContext.PackNotFound,
                        request.PackReference.Id
                    ),
                    "Try:"
                );
            }

            json?.Write(MapFailure(json, request, promptedParameters.Rejection));
            return exitCode;
        }

        request = request with { ParameterValues = parameters };
        return dryRun
            ? await PreviewInstallAsync(workspaceDirectory, request, json)
            : await ExecuteInstallAsync(
                workspaceDirectory,
                request,
                noFileChangeOutput,
                cancellationToken
            );
    }

    private async Task<int> ExecuteInstallAsync(
        string workspaceDirectory,
        PackInstallationRequest request,
        bool noFileChangeOutput,
        CancellationToken cancellationToken
    )
    {
        TimeSpan? managedFileChangesDuration = null;
        PackUpdatePlan? appliedPlan = null;
        PackSourceSelection? sourceSelection = null;
        var exitCode =
            request.ScriptMode == ScriptExecutionMode.Prompt
                ? await packLifecycleService.InstallAsync(
                    workspaceDirectory,
                    request,
                    duration => managedFileChangesDuration = duration,
                    plan => appliedPlan = plan,
                    selection => sourceSelection = selection,
                    cancellationToken: cancellationToken
                )
                : await console.RunWithStatusAsync(
                    $"Installing {request.PackReference.Id}...",
                    () =>
                        packLifecycleService.InstallAsync(
                            workspaceDirectory,
                            request,
                            duration => managedFileChangesDuration = duration,
                            plan => appliedPlan = plan,
                            selection => sourceSelection = selection,
                            cancellationToken: cancellationToken
                        )
                );
        if (exitCode == 0)
        {
            var installedId = PackRenameMigrator
                .Translate(request.PackReference, appliedPlan?.Renames ?? [])
                .Id;
            var installedVersion = await packLifecycleService.GetInstalledVersionAsync(
                workspaceDirectory,
                installedId
            );
            if (installedVersion.Value is not { } version)
            {
                return console.Fail(installedVersion.Error);
            }

            console.Info(string.Empty);
            console.Success(
                $"Installed '{installedId}' (version '{version}') in {CliDuration.Format(managedFileChangesDuration ?? TimeSpan.Zero)}"
            );
            if (sourceSelection is not null)
            {
                console.MarkupInfo(PackDryRunFormatter.FormatSourceSelection(sourceSelection));
            }
            if (!noFileChangeOutput && appliedPlan is not null)
            {
                WriteMarkup(PackDryRunFormatter.FormatAppliedFileChanges(appliedPlan));
            }
            nextStepRenderer.Render(
                nextStepAdvisor.Recommend(NextStepContext.PackInstalled, installedId)
            );
        }

        return exitCode;
    }

    private async Task<int> PreviewInstallAsync(
        string workspaceDirectory,
        PackInstallationRequest request,
        PackPlanJsonOutput? json
    )
    {
        var plannedInstall = await packLifecycleService.DryRunInstallAsync(
            workspaceDirectory,
            request
        );
        if (plannedInstall.Value is not { } preview)
        {
            json?.Write(MapFailure(json, request, plannedInstall.Rejection));
            return console.Fail(plannedInstall.Error);
        }

        if (json is not null)
        {
            return json.Write(
                PackPlanJsonMapper.MapInstall(
                    json.Trace,
                    request.PackReference,
                    preview.UpdatePlan,
                    null
                )
            );
        }

        foreach (var line in PackDryRunFormatter.FormatInstall(preview))
        {
            console.MarkupInfo(line);
        }

        return 0;
    }

    private static PackPlanJsonDocument MapFailure(
        PackPlanJsonOutput json,
        PackInstallationRequest request,
        PackPlanRejection? rejection
    ) =>
        PackPlanJsonMapper.MapInstall(
            json.Trace,
            request.PackReference,
            null,
            new PackPlanFailure(rejection)
        );

    private void WriteMarkup(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            console.MarkupInfo(line);
        }
    }

    private ManifestOperationResult<PackInstallationRequest> CreateInstallationRequest(
        string workspaceDirectory,
        string packReference,
        string? destination,
        string[] directoryRemappings,
        string[] fileRemappings,
        bool adoptExisting,
        string[] parameters,
        bool noVariables,
        string[] skippedVariables,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool saveRemapping
    ) =>
        PackInstallationRequest.Create(
            fileSystem,
            workspaceDirectory,
            packReference,
            destination,
            adoptExisting,
            parameters,
            noVariables,
            skippedVariables,
            directoryRemappings,
            fileRemappings,
            scriptMode,
            skipInstructions,
            saveRemapping
        );

    private async Task<int?> WarnWhenRootAlreadyInstalledAsync(
        string workspaceDirectory,
        PackReference packReference,
        bool skipInstalledRoots
    )
    {
        if (!skipInstalledRoots)
        {
            return null;
        }

        var installed = await packLifecycleService.IsRequestedRootInstalledAsync(
            workspaceDirectory,
            packReference
        );
        if (!installed.IsSuccess)
        {
            return console.Fail(installed.Error);
        }

        if (!installed.Value)
        {
            return null;
        }

        console.Warning($"Pack '{packReference.Id}' is already installed.");
        return 0;
    }

    private IReadOnlyDictionary<string, IReadOnlyList<string>> PromptForParameters(
        IReadOnlyList<PackParameterPrompt> prompts
    )
    {
        return prompts.ToDictionary(
            prompt => prompt.Id,
            prompt => console.PromptValues(prompt),
            StringComparer.Ordinal
        );
    }
}
