using System.CommandLine;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;

namespace Lunapack.Cli.Packs.Authoring.Commands;

internal sealed class PackReferenceAuthoringCommands(PackAuthoringCommandContext context)
{
    public Command CreateAddReferenceCommand(
        string projectDirectory,
        Option<string?> workspaceOption
    ) =>
        CreateReferenceCommand(
            "reference",
            projectDirectory,
            workspaceOption,
            replaceByDefault: false
        );

    public IReadOnlyList<Command> CreateSetCommands(
        string projectDirectory,
        Option<string?> workspaceOption
    ) =>
        [
            CreateReferenceCommand(
                "reference",
                projectDirectory,
                workspaceOption,
                replaceByDefault: true
            ),
            CreateParameterCommand(projectDirectory, workspaceOption),
        ];

    public IReadOnlyList<Command> CreateRemoveCommands(
        string projectDirectory,
        Option<string?> workspaceOption
    ) =>
        [
            CreateRemoveNamedCommand("reference", projectDirectory, workspaceOption),
            CreateRemoveNamedCommand("parameter", projectDirectory, workspaceOption),
        ];

    private Command CreateReferenceCommand(
        string name,
        string projectDirectory,
        Option<string?> workspaceOption,
        bool replaceByDefault
    )
    {
        var idArgument = new Argument<string>("id");
        var versionArgument = new Argument<string>("version");
        var parameterOption = new Option<string[]>("--parameter", "-p");
        var conditionOption = new Option<string?>("--condition", "-c");
        var disabledHookOption = new Option<string[]>("--disable-hook");
        disabledHookOption.CompletionSources.Add(PackHookAuthoringRules.Names);
        var remapDirectoryOption = new Option<string[]>("--remap-directory");
        var remapFileOption = new Option<string[]>("--remap-file");
        var replaceOption = new Option<bool>("--replace");
        var command = new Command(name, "Add or replace a composite pack reference.")
        {
            idArgument,
            versionArgument,
            parameterOption,
            conditionOption,
            disabledHookOption,
            remapDirectoryOption,
            remapFileOption,
            replaceOption,
        };
        command.SetAction(async parseResult =>
            await SetReferenceAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                parseResult.GetValue(idArgument),
                parseResult.GetValue(versionArgument),
                parseResult.GetValue(parameterOption) ?? [],
                parseResult.GetValue(conditionOption),
                parseResult.GetValue(disabledHookOption) ?? [],
                parseResult.GetValue(remapDirectoryOption) ?? [],
                parseResult.GetValue(remapFileOption) ?? [],
                replaceByDefault || parseResult.GetValue(replaceOption)
            )
        );
        return command;
    }

    private async Task<int> SetReferenceAsync(
        string workspace,
        string? id,
        string? version,
        string[] rawBindings,
        string? condition,
        string[] hooks,
        string[] directoryRemappings,
        string[] fileRemappings,
        bool replace
    )
    {
        var bindings = ParseBindings(rawBindings);
        var remapping = ManagedFileTargetRemapping.Create(
            context.FileSystem,
            workspace,
            directoryRemappings,
            fileRemappings
        );
        if (
            string.IsNullOrEmpty(id)
            || version is null
            || !ManifestModelValidator.IsSemanticVersion(version)
            || bindings.Value is not { } parameters
            || remapping.Value is not { } parsedRemapping
            || hooks.Any(hook => !PackHookAuthoringRules.IsSupported(hook))
        )
        {
            return context.Console.Fail(
                bindings.Error
                    ?? remapping.Error
                    ?? "Reference requires an ID, exact version, valid hooks, and valid remappings."
            );
        }

        var result = await context.UpdateManifestAsync(
            workspace,
            manifest =>
            {
                var existing = manifest.Packs.FindIndex(reference =>
                    string.Equals(reference.Id, id, StringComparison.Ordinal)
                );
                if (existing >= 0 && !replace)
                {
                    return $"Pack reference '{id}' already exists; use '--replace'.";
                }

                var reference = new PackManifest.PackReference
                {
                    Id = id,
                    Version = version,
                    Condition = condition,
                    Parameters = parameters,
                    DisabledHooks = [.. hooks],
                    Remap = parsedRemapping.HasMappings ? parsedRemapping.ToManifest() : null,
                };
                if (existing >= 0)
                {
                    manifest.Packs[existing] = reference;
                }
                else
                {
                    manifest.Packs.Add(reference);
                }

                return null;
            }
        );
        return context.ReportMutation(result, $"Set pack reference '{id}'.");
    }

    private Command CreateParameterCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var nameArgument = new Argument<string>("name");
        var typeArgument = new Argument<string>("type");
        typeArgument.CompletionSources.Add("bool", "enum", "string");
        var valueOption = new Option<string[]>("--value", "-v");
        var requiredOption = new Option<bool>("--required");
        var requiredWhenOption = new Option<string?>("--required-when");
        var defaultOption = new Option<string[]>("--default");
        var multipleOption = new Option<bool>("--multiple");
        var displayNameOption = new Option<string?>("--display-name");
        var descriptionOption = new Option<string?>("--description", "-d");
        var command = new Command("parameter", "Set a pack parameter.")
        {
            nameArgument,
            typeArgument,
            valueOption,
            requiredOption,
            requiredWhenOption,
            defaultOption,
            multipleOption,
            displayNameOption,
            descriptionOption,
        };
        command.SetAction(async parseResult =>
        {
            var name = parseResult.GetValue(nameArgument);
            var type = parseResult.GetValue(typeArgument);
            if (string.IsNullOrEmpty(name) || type is not ("string" or "bool" or "enum"))
            {
                return context.Console.Fail(
                    "Parameter requires a name and type: string, bool, or enum."
                );
            }

            var values = parseResult.GetValue(valueOption) ?? [];
            var multiple = parseResult.GetValue(multipleOption);
            var required = parseResult.GetValue(requiredOption);
            var requiredWhen = parseResult.GetValue(requiredWhenOption);
            if (required && requiredWhen is not null)
            {
                return context.Console.Fail(
                    "Parameter cannot declare both --required and --required-when."
                );
            }

            var defaultValue = ParseParameterDefault(
                type,
                parseResult.GetValue(defaultOption) ?? [],
                multiple
            );
            if (!defaultValue.IsSuccess)
            {
                return context.Console.Fail(defaultValue.Error);
            }

            var result = await context.UpdateManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest =>
                {
                    manifest.Parameters[name] = new PackManifest.PackParameter
                    {
                        Type = type,
                        Required = required ? true : null,
                        RequiredWhen = requiredWhen,
                        Default = defaultValue.Value,
                        Multiple = multiple ? true : null,
                        Values = string.Equals(type, "enum", StringComparison.Ordinal)
                            ? [.. values]
                            : null,
                        DisplayName = parseResult.GetValue(displayNameOption),
                        Description = parseResult.GetValue(descriptionOption),
                    };
                    return null;
                }
            );
            return context.ReportMutation(result, $"Set parameter '{name}'.");
        });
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
                return context.Console.Fail($"A {kind} name is required.");
            }

            var result = await context.UpdateManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest => RemoveNamed(manifest, kind, name)
            );
            return context.ReportMutation(result, $"Removed {kind} '{name}'.");
        });
        return command;
    }

    private static string? RemoveNamed(PackManifest manifest, string kind, string name) =>
        kind switch
        {
            "reference" => manifest.Packs.RemoveAll(reference =>
                string.Equals(reference.Id, name, StringComparison.Ordinal)
            ) == 1
                ? null
                : $"Pack reference '{name}' was not found.",
            "parameter" => manifest.Parameters.Remove(name)
                ? null
                : $"Parameter '{name}' was not found.",
            _ => $"Unsupported removal type '{kind}'.",
        };

    private static ManifestOperationResult<Dictionary<string, object>> ParseBindings(
        IEnumerable<string> values
    )
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            var separator = value.IndexOf('=');
            if (separator <= 0)
            {
                return ManifestOperationResult<Dictionary<string, object>>.Failure(
                    "Parameter bindings must use <name>=<value>."
                );
            }

            var name = value[..separator];
            var raw = value[(separator + 1)..];
            result[name] = bool.TryParse(raw, out var boolean) ? boolean : raw;
        }

        return ManifestOperationResult<Dictionary<string, object>>.Success(result);
    }

    private static ManifestOperationResult<object?> ParseParameterDefault(
        string type,
        string[] values,
        bool multiple
    )
    {
        if (multiple)
        {
            return string.Equals(type, "enum", StringComparison.Ordinal)
                ? ManifestOperationResult<object?>.Success(values.ToList())
                : ManifestOperationResult<object?>.Failure(
                    "Only enum parameters can be multi-select."
                );
        }

        if (values.Length > 1)
        {
            return ManifestOperationResult<object?>.Failure(
                "Scalar parameters accept at most one default value."
            );
        }

        if (values.Length == 0)
        {
            return ManifestOperationResult<object?>.Success(null);
        }

        var value = values[0];
        return string.Equals(type, "bool", StringComparison.Ordinal)
            ? bool.TryParse(value, out var booleanValue)
                ? ManifestOperationResult<object?>.Success(booleanValue)
                : ManifestOperationResult<object?>.Failure(
                    "Boolean parameter default must be 'true' or 'false'."
                )
            : ManifestOperationResult<object?>.Success(value);
    }
}
