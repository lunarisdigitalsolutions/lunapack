using System.CommandLine;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.Authoring;

internal sealed class PackAuthoringCommandHandler(
    IFileSystem fileSystem,
    PackManifestStore manifestStore,
    CliPreferenceService preferenceService,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    NextStepAdvisor nextStepAdvisor,
    NextStepRenderer nextStepRenderer,
    CliConsole console,
    GitRefResolver? gitRefResolver,
    GitTransportPolicy transportPolicy,
    PackAuthoringValidationService validationService
)
{
    private readonly PackAuthoringCommandContext _context = new(
        fileSystem,
        manifestStore,
        preferenceService,
        workspaceDirectoryResolver,
        nextStepAdvisor,
        nextStepRenderer,
        console,
        gitRefResolver,
        transportPolicy,
        validationService
    );
    private PackSourceAuthoringCommands SourceCommands => new(_context);
    private PackManagedFileAuthoringCommands ManagedFileCommands => new(_context);
    private PackHookAuthoringCommands HookCommands => new(_context);
    private PackReferenceAuthoringCommands ReferenceCommands => new(_context);

    public Command CreateCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = new Command("pack", "Author a local pack manifest.")
        {
            CreateInitCommand(projectDirectory, workspaceOption),
            CreateAddCommand(projectDirectory, workspaceOption),
            CreateSetCommand(projectDirectory, workspaceOption),
            CreateRemoveCommand(projectDirectory, workspaceOption),
            CreateDisplayCommand("list", projectDirectory, workspaceOption),
            CreateDisplayCommand("show", projectDirectory, workspaceOption),
            CreateDisplayCommand("hooks", projectDirectory, workspaceOption),
            CreateDisplayCommand("sources", projectDirectory, workspaceOption),
            CreateValidateCommand(projectDirectory, workspaceOption),
        };
        command.SetAction(parseResult =>
        {
            var workspace = ResolveWorkspace(parseResult, projectDirectory, workspaceOption);
            var manifestPath = fileSystem.Path.Combine(workspace, PackManifestStore.FileName);
            RenderNextSteps(
                fileSystem.File.Exists(manifestPath)
                    ? NextStepContext.PackManifestPresent
                    : NextStepContext.PackManifestMissing
            );
            return 0;
        });
        return command;
    }

    private Command CreateInitCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var idOption = new Option<string?>("--id") { Description = "Pack ID." };
        var versionOption = new Option<string?>("--version") { Description = "Semantic version." };
        var authorOption = new Option<string?>("--author") { Description = "Pack author." };
        var licenseOption = new Option<string?>("--license") { Description = "Pack license." };
        var command = new Command("init", "Create a pack manifest.")
        {
            idOption,
            versionOption,
            authorOption,
            licenseOption,
        };
        command.SetAction(async parseResult =>
        {
            var id = GetPackId(parseResult.GetValue(idOption));
            if (id is null)
            {
                return 1;
            }

            var author = GetRequiredValue(
                parseResult.GetValue(authorOption),
                "--author",
                "Pack author:"
            );
            if (author is null)
            {
                return 1;
            }

            var license = GetRequiredValue(
                parseResult.GetValue(licenseOption),
                "--license",
                "Pack license:",
                "MIT"
            );
            if (license is null)
            {
                return 1;
            }

            var version = parseResult.GetValue(versionOption) ?? "1.0.0";
            var result = await CreateManifestAsync(
                ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                new PackManifest
                {
                    Id = id,
                    Version = version,
                    Author = author,
                    License = license,
                }
            );
            if (result.Value is null)
            {
                return console.Fail(result.Error);
            }

            console.Info("Pack created.");
            RenderNextSteps(NextStepContext.PackInitialized);
            return 0;
        });
        return command;
    }

    private string? GetRequiredValue(
        string? value,
        string optionName,
        string prompt,
        string? defaultValue = null
    )
    {
        if (!string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (console.IsInteractive)
        {
            var promptedValue = console.PromptText(prompt, defaultValue);
            return string.IsNullOrEmpty(promptedValue) ? defaultValue : promptedValue;
        }

        console.Fail($"Missing required option '{optionName}'.");
        return null;
    }

    private string? GetPackId(string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            return ValidatePackId(value) ? value : null;
        }

        if (!console.IsInteractive)
        {
            console.Fail("Missing required option '--id'.");
            return null;
        }

        while (true)
        {
            var promptedValue = console.PromptText("Pack ID:");
            if (ValidatePackId(promptedValue))
            {
                return promptedValue;
            }
        }
    }

    private bool ValidatePackId(string value)
    {
        if (ManifestModelValidator.IsPackId(value))
        {
            return true;
        }

        console.Error($"Pack ID '{value}' must use hyphen-separated alphanumeric segments.");
        return false;
    }

    private Command CreateAddCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = new Command("add", "Add pack content.")
        {
            HookCommands.CreateAddCommand(projectDirectory, workspaceOption),
            SourceCommands.CreateAddCommand(projectDirectory, workspaceOption),
            ReferenceCommands.CreateAddReferenceCommand(projectDirectory, workspaceOption),
            CreateTagCommand("tag", projectDirectory, workspaceOption, false),
        };
        foreach (
            var managedFileCommand in ManagedFileCommands.CreateAddCommands(
                projectDirectory,
                workspaceOption
            )
        )
        {
            command.Subcommands.Add(managedFileCommand);
        }

        return command;
    }

    private Command CreateSetCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var propertyArgument = new Argument<string>("property");
        propertyArgument.CompletionSources.Add(
            "author",
            "description",
            "homepage",
            "id",
            "license",
            "name",
            "version"
        );
        var valueArgument = new Argument<string>("value");
        var command = new Command("set", "Set pack metadata.") { propertyArgument, valueArgument };
        command.SetAction(async parseResult =>
        {
            var property = parseResult.GetValue(propertyArgument);
            var value = parseResult.GetValue(valueArgument);
            if (property is null || value is null)
            {
                return console.Fail("A property and value are required.");
            }

            var result = await UpdateManifestAsync(
                ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest => SetMetadata(manifest, property, value)
            );
            return ReportMutation(result, $"Set '{property}'.");
        });
        foreach (
            var setCommand in ReferenceCommands.CreateSetCommands(projectDirectory, workspaceOption)
        )
        {
            command.Add(setCommand);
        }

        return command;
    }

    private Command CreateTagCommand(
        string name,
        string projectDirectory,
        Option<string?> workspaceOption,
        bool remove
    )
    {
        var valueArgument = new Argument<string>("value");
        var command = new Command(name, remove ? "Remove a pack tag." : "Add a pack tag.")
        {
            valueArgument,
        };
        command.SetAction(async parseResult =>
        {
            var value = parseResult.GetValue(valueArgument);
            if (string.IsNullOrEmpty(value))
            {
                return console.Fail("A non-empty tag is required.");
            }

            var result = await UpdateManifestAsync(
                ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest =>
                {
                    if (remove)
                    {
                        return manifest.Tags.Remove(value) ? null : $"Tag '{value}' was not found.";
                    }

                    if (manifest.Tags.Contains(value, StringComparer.Ordinal))
                    {
                        return $"Tag '{value}' already exists.";
                    }

                    manifest.Tags.Add(value);
                    manifest.Tags.Sort(StringComparer.Ordinal);
                    return null;
                }
            );
            return ReportMutation(result, $"{(remove ? "Removed" : "Added")} tag '{value}'.");
        });
        return command;
    }

    private Command CreateRemoveCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = ManagedFileCommands.CreateRemoveCommand(projectDirectory, workspaceOption);
        command.Add(SourceCommands.CreateRemoveCommand(projectDirectory, workspaceOption));
        command.Add(HookCommands.CreateRemoveCommand(projectDirectory, workspaceOption));
        foreach (
            var removeCommand in ReferenceCommands.CreateRemoveCommands(
                projectDirectory,
                workspaceOption
            )
        )
        {
            command.Add(removeCommand);
        }
        command.Add(CreateRemoveNamedCommand("metadata", projectDirectory, workspaceOption));
        command.Add(CreateTagCommand("tag", projectDirectory, workspaceOption, true));
        return command;
    }

    private Command CreateRemoveNamedCommand(
        string kind,
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var nameArgument = new Argument<string>("name");
        var command = new Command(kind, $"Remove pack {kind}.") { nameArgument };
        command.SetAction(async parseResult =>
        {
            var name = parseResult.GetValue(nameArgument);
            if (string.IsNullOrEmpty(name))
            {
                return console.Fail($"A {kind} name is required.");
            }

            var result = await UpdateManifestAsync(
                ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest => RemoveNamed(manifest, kind, name)
            );
            return ReportMutation(result, $"Removed {kind} '{name}'.");
        });
        return command;
    }

    private Command CreateDisplayCommand(
        string name,
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var command = new Command(name, $"Display local pack {name}.");
        command.SetAction(async parseResult =>
        {
            var result = await LoadManifestAsync(
                ResolveWorkspace(parseResult, projectDirectory, workspaceOption)
            );
            if (result.Value is not { } manifest)
            {
                return console.Fail(result.Error);
            }

            var renderables = name switch
            {
                "list" => PackAuthoringFormatter.FormatList(manifest),
                "hooks" => PackAuthoringFormatter.FormatHooks(manifest),
                "show" => PackAuthoringFormatter.FormatSummary(manifest),
                "sources" => PackAuthoringFormatter.FormatSources(manifest),
                _ => throw new InvalidOperationException(
                    $"Unsupported pack display command '{name}'."
                ),
            };
            foreach (var renderable in renderables)
            {
                console.Render(renderable);
            }

            RenderNextSteps(NextStepContext.PackDisplayed);
            return 0;
        });
        return command;
    }

    private Command CreateValidateCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var allowHiddenCharactersOption = new Option<bool>("--allow-hidden-characters")
        {
            Description = "Continue after reviewing high-confidence hidden Unicode findings.",
        };
        var command = new Command("validate", "Validate the local pack manifest.")
        {
            allowHiddenCharactersOption,
        };
        command.SetAction(async parseResult =>
        {
            var workspace = ResolveWorkspace(parseResult, projectDirectory, workspaceOption);
            var resourceLimitsResult = await ResolveResourceLimitsAsync(workspace);
            if (resourceLimitsResult.Value is not { } resourceLimits)
            {
                return console.Fail(resourceLimitsResult.Error);
            }

            var result = await manifestStore.LoadAsync(workspace, resourceLimits.PackManifestBytes);
            if (result.Value is not { } manifest)
            {
                return console.Fail(result.Error);
            }

            var enumeratedFiles = PackSnapshotFileEnumerator.Enumerate(
                fileSystem,
                workspace,
                manifest.Id,
                resourceLimits
            );
            if (enumeratedFiles.Value is not { } sourceFiles)
            {
                return console.Fail(enumeratedFiles.Error);
            }

            var issues = await PackManifestValidator.ValidateAsync(manifest, sourceFiles);
            if (issues.Count > 0)
            {
                foreach (var issue in issues)
                {
                    console.Error(issue);
                }

                return 1;
            }

            var externalValidation = await validationService.ValidateExternalSourcesAsync(
                workspace,
                workspace,
                manifest,
                resourceLimits,
                parseResult.GetValue(allowHiddenCharactersOption)
            );
            if (!externalValidation.IsSuccess)
            {
                return console.Fail(externalValidation.Error);
            }

            var usedAliases = manifest
                .ManagedFiles.Select(file =>
                    PackManagedFileSelector.Create(file).Value?.SourceAlias
                )
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal);
            foreach (var alias in manifest.Sources.Keys.Except(usedAliases, StringComparer.Ordinal))
            {
                console.Warning($"Source alias '{alias}' is unused.");
            }

            console.Info("Manifest valid.");
            RenderNextSteps(NextStepContext.PackValidated);
            return 0;
        });
        return command;
    }

    private async Task<ManifestOperationResult<PackManifest>> CreateManifestAsync(
        string workspace,
        PackManifest manifest
    )
    {
        var limits = await ResolveResourceLimitsAsync(workspace);
        return limits.Value is { } resourceLimits
            ? await manifestStore.CreateAsync(workspace, manifest, resourceLimits.PackManifestBytes)
            : ManifestOperationResult<PackManifest>.Failure(limits.Error!, limits.ErrorKind);
    }

    private async Task<ManifestOperationResult<PackManifest>> LoadManifestAsync(string workspace)
    {
        var limits = await ResolveResourceLimitsAsync(workspace);
        return limits.Value is { } resourceLimits
            ? await manifestStore.LoadAsync(workspace, resourceLimits.PackManifestBytes)
            : ManifestOperationResult<PackManifest>.Failure(limits.Error!, limits.ErrorKind);
    }

    private async Task<ManifestOperationResult<PackManifest>> UpdateManifestAsync(
        string workspace,
        Func<PackManifest, string?> mutation
    )
    {
        var limits = await ResolveResourceLimitsAsync(workspace);
        return limits.Value is { } resourceLimits
            ? await manifestStore.UpdateAsync(workspace, mutation, resourceLimits.PackManifestBytes)
            : ManifestOperationResult<PackManifest>.Failure(limits.Error!, limits.ErrorKind);
    }

    private async Task<ManifestOperationResult<ResourceLimits>> ResolveResourceLimitsAsync(
        string workspace
    )
    {
        var preferences = await preferenceService.ResolveAsync(workspace);
        return preferences.Value is { } effectivePreferences
            ? ManifestOperationResult<ResourceLimits>.Success(effectivePreferences.ResourceLimits)
            : ManifestOperationResult<ResourceLimits>.Failure(
                preferences.Error ?? "Unable to resolve CLI preferences.",
                preferences.ErrorKind
            );
    }

    private string ResolveWorkspace(
        ParseResult parseResult,
        string projectDirectory,
        Option<string?> workspaceOption
    ) =>
        workspaceDirectoryResolver.Resolve(projectDirectory, parseResult.GetValue(workspaceOption));

    private static string? SetMetadata(PackManifest manifest, string property, string value)
    {
        switch (property)
        {
            case "id":
                manifest.Id = value;
                break;
            case "name":
                manifest.Name = value;
                break;
            case "version":
                manifest.Version = value;
                break;
            case "description":
                manifest.Description = value;
                break;
            case "author":
                manifest.Author = value;
                break;
            case "homepage":
                manifest.Homepage = value;
                break;
            case "license":
                manifest.License = value;
                break;
            default:
                return $"Unsupported pack property '{property}'.";
        }

        return null;
    }

    private static string? RemoveNamed(PackManifest manifest, string kind, string name)
    {
        switch (kind)
        {
            case "reference":
                return
                    manifest.Packs.RemoveAll(reference =>
                        string.Equals(reference.Id, name, StringComparison.Ordinal)
                    ) == 1
                    ? null
                    : $"Pack reference '{name}' was not found.";
            case "parameter":
                return manifest.Parameters.Remove(name)
                    ? null
                    : $"Parameter '{name}' was not found.";
            case "metadata":
                if (name is "id" or "version")
                {
                    return $"Required metadata '{name}' cannot be removed.";
                }

                return SetOptionalMetadata(manifest, name);
            default:
                return $"Unsupported removal type '{kind}'.";
        }
    }

    private static string? SetOptionalMetadata(PackManifest manifest, string name)
    {
        switch (name)
        {
            case "name":
                manifest.Name = null;
                break;
            case "description":
                manifest.Description = null;
                break;
            case "author":
                manifest.Author = null;
                break;
            case "homepage":
                manifest.Homepage = null;
                break;
            case "license":
                manifest.License = null;
                break;
            default:
                return $"Unsupported pack property '{name}'.";
        }

        return null;
    }

    private int ReportMutation(
        ManifestOperationResult<PackManifest> result,
        string successMessage,
        NextStepContext context = NextStepContext.PackModified,
        string? value = null
    )
    {
        if (result.Value is null)
        {
            return console.Fail(result.Error);
        }

        console.Info(successMessage);
        RenderNextSteps(context, value);
        return 0;
    }

    private void RenderNextSteps(NextStepContext context, string? value = null) =>
        nextStepRenderer.Render(nextStepAdvisor.Recommend(context, value), "Next steps:");
}
