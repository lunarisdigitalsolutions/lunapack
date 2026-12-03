using System.CommandLine;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;

namespace Lunapack.Cli.Packs.Authoring.Commands;

internal sealed class PackMetadataAuthoringCommands(PackAuthoringCommandContext context)
{
    public Command CreateInitCommand(string projectDirectory, Option<string?> workspaceOption)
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

            var result = await context.CreateManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                new PackManifest
                {
                    Id = id,
                    Version = parseResult.GetValue(versionOption) ?? "1.0.0",
                    Author = author,
                    License = license,
                }
            );
            if (result.Value is null)
            {
                return context.Console.Fail(result.Error);
            }

            context.Console.Info("Pack created.");
            context.RenderNextSteps(NextStepContext.PackInitialized);
            return 0;
        });
        return command;
    }

    public Command CreateSetCommand(string projectDirectory, Option<string?> workspaceOption)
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
                return context.Console.Fail("A property and value are required.");
            }

            var result = await context.UpdateManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest => SetMetadata(manifest, property, value)
            );
            return context.ReportMutation(result, $"Set '{property}'.");
        });
        return command;
    }

    public Command CreateAddTagCommand(string projectDirectory, Option<string?> workspaceOption) =>
        CreateTagCommand("tag", projectDirectory, workspaceOption, remove: false);

    public Command CreateRemoveTagCommand(
        string projectDirectory,
        Option<string?> workspaceOption
    ) => CreateTagCommand("tag", projectDirectory, workspaceOption, remove: true);

    public Command CreateRemoveMetadataCommand(
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var nameArgument = new Argument<string>("name");
        var command = new Command("metadata", "Remove pack metadata.") { nameArgument };
        command.SetAction(async parseResult =>
        {
            var name = parseResult.GetValue(nameArgument);
            if (string.IsNullOrEmpty(name))
            {
                return context.Console.Fail("A metadata name is required.");
            }

            var result = await context.UpdateManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest => RemoveMetadata(manifest, name)
            );
            return context.ReportMutation(result, $"Removed metadata '{name}'.");
        });
        return command;
    }

    public Command CreateDisplayCommand(
        string name,
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var command = new Command(name, $"Display local pack {name}.");
        command.SetAction(async parseResult =>
        {
            var result = await context.LoadManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption)
            );
            if (result.Value is not { } manifest)
            {
                return context.Console.Fail(result.Error);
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
                context.Console.Render(renderable);
            }

            context.RenderNextSteps(NextStepContext.PackDisplayed);
            return 0;
        });
        return command;
    }

    public Command CreateValidateCommand(string projectDirectory, Option<string?> workspaceOption)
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
            var workspace = context.ResolveWorkspace(
                parseResult,
                projectDirectory,
                workspaceOption
            );
            var resourceLimitsResult = await context.ResolveResourceLimitsAsync(workspace);
            if (resourceLimitsResult.Value is not { } resourceLimits)
            {
                return context.Console.Fail(resourceLimitsResult.Error);
            }

            var result = await context.ManifestStore.LoadAsync(
                workspace,
                resourceLimits.PackManifestBytes
            );
            if (result.Value is not { } manifest)
            {
                return context.Console.Fail(result.Error);
            }

            var enumeratedFiles = PackSnapshotFileEnumerator.Enumerate(
                context.FileSystem,
                workspace,
                manifest.Id,
                resourceLimits
            );
            if (enumeratedFiles.Value is not { } sourceFiles)
            {
                return context.Console.Fail(enumeratedFiles.Error);
            }

            var issues = await PackManifestValidator.ValidateAsync(manifest, sourceFiles);
            if (issues.Count > 0)
            {
                foreach (var issue in issues)
                {
                    context.Console.Error(issue);
                }

                return 1;
            }

            var externalValidation = await context.ValidationService.ValidateExternalSourcesAsync(
                workspace,
                workspace,
                manifest,
                resourceLimits,
                parseResult.GetValue(allowHiddenCharactersOption)
            );
            if (!externalValidation.IsSuccess)
            {
                return context.Console.Fail(externalValidation.Error);
            }

            WarnUnusedAliases(manifest);

            context.Console.Info("Manifest valid.");
            context.RenderNextSteps(NextStepContext.PackValidated);
            return 0;
        });
        return command;
    }

    private void WarnUnusedAliases(PackManifest manifest)
    {
        var usedAliases = manifest
            .ManagedFiles.Select(file => PackManagedFileSelector.Create(file).Value?.SourceAlias)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        foreach (var alias in manifest.Sources.Keys.Except(usedAliases, StringComparer.Ordinal))
        {
            context.Console.Warning($"Source alias '{alias}' is unused.");
        }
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
                return context.Console.Fail("A non-empty tag is required.");
            }

            var result = await context.UpdateManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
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
            return context.ReportMutation(
                result,
                $"{(remove ? "Removed" : "Added")} tag '{value}'."
            );
        });
        return command;
    }

    private string? GetPackId(string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            return ValidatePackId(value) ? value : null;
        }

        if (!context.Console.IsInteractive)
        {
            context.Console.Fail("Missing required option '--id'.");
            return null;
        }

        while (true)
        {
            var promptedValue = context.Console.PromptText("Pack ID:");
            if (ValidatePackId(promptedValue))
            {
                return promptedValue;
            }
        }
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

        if (context.Console.IsInteractive)
        {
            var promptedValue = context.Console.PromptText(prompt, defaultValue);
            return string.IsNullOrEmpty(promptedValue) ? defaultValue : promptedValue;
        }

        context.Console.Fail($"Missing required option '{optionName}'.");
        return null;
    }

    private bool ValidatePackId(string value)
    {
        if (ManifestModelValidator.IsPackId(value))
        {
            return true;
        }

        context.Console.Error(
            $"Pack ID '{value}' must use hyphen-separated alphanumeric segments."
        );
        return false;
    }

    private static string? RemoveMetadata(PackManifest manifest, string name)
    {
        if (name is "id" or "version")
        {
            return $"Required metadata '{name}' cannot be removed.";
        }

        return SetOptionalMetadata(manifest, name);
    }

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
}
