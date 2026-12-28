using System.CommandLine;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;

namespace Lunapack.Cli.Packs.Authoring.Commands;

internal sealed class PackManagedFileAuthoringCommands(PackAuthoringCommandContext context)
{
    public IReadOnlyList<Command> CreateAddCommands(
        string projectDirectory,
        Option<string?> workspaceOption
    ) =>
        [
            CreateManagedFileCommand("file", projectDirectory, workspaceOption),
            CreateManagedFileCommand("directory", projectDirectory, workspaceOption),
            CreateManagedFileCommand("glob", projectDirectory, workspaceOption),
        ];

    public Command CreateRemoveCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var selectorArgument = new Argument<string?>("selector")
        {
            Arity = ArgumentArity.ZeroOrOne,
        };
        var command = new Command("rm", "Remove pack content.") { selectorArgument };
        command.Aliases.Add("remove");
        command.SetAction(async parseResult =>
        {
            var selector = parseResult.GetValue(selectorArgument);
            if (string.IsNullOrEmpty(selector))
            {
                return context.Console.Fail("A managed selector is required.");
            }

            var workspace = context.ResolveWorkspace(
                parseResult,
                projectDirectory,
                workspaceOption
            );
            var normalizedResult = NormalizeSelector(workspace, "glob", selector);
            if (normalizedResult.Value is not { } normalized)
            {
                return context.Console.Fail(normalizedResult.Error);
            }

            var result = await context.UpdateManifestAsync(workspace, manifest =>
            {
                var matches = manifest
                    .ManagedFiles.Select((file, index) => (File: file, Index: index))
                    .Where(item =>
                        string.Equals(GetSelector(item.File), normalized, StringComparison.Ordinal)
                    )
                    .ToArray();
                if (matches.Length != 1)
                {
                    return $"Managed selector '{normalized}' must match exactly one entry.";
                }

                manifest.ManagedFiles.RemoveAt(matches[0].Index);
                return null;
            });
            return context.ReportMutation(result, $"Removed managed selector '{normalized}'.");
        });
        return command;
    }

    private Command CreateManagedFileCommand(
        string selectorKind,
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var pathArgument = new Argument<string>("path") { Description = $"{selectorKind} path." };
        var targetOption = new Option<string?>("--target", "-t")
        {
            Description = "Managed target path.",
        };
        var strategyOption = new Option<string?>("--strategy", "-s")
        {
            Description = "Strategy as <type>:<method>.",
        };
        var templateOption = new Option<bool>("--template")
        {
            Description = "Render with Scriban.",
        };
        var templateFormatOption = new Option<string?>("--template-format")
        {
            Description = "Format for --template output (json).",
        };
        var conditionOption = new Option<string?>("--condition", "-c")
        {
            Description = "Managed-file condition.",
        };
        var sourceOption = new Option<string?>("--source")
        {
            Description = "Pack-local source alias declared in this manifest.",
        };
        var excludeOption = new Option<string[]>("--exclude")
        {
            Description = "Exclusion pattern relative to the selector root.",
            Arity = ArgumentArity.OneOrMore,
            AllowMultipleArgumentsPerToken = false,
        };
        var flattenOption = new Option<bool>("--flatten")
        {
            Description = "Place every selected file directly under the target directory.",
        };
        var command = new Command(selectorKind, $"Add a managed {selectorKind}.")
        {
            pathArgument,
            targetOption,
            strategyOption,
            templateOption,
            templateFormatOption,
            conditionOption,
            sourceOption,
            excludeOption,
            flattenOption,
        };
        command.RejectOptionsAsValues(dashlessOptions: [templateFormatOption]);
        command.SetAction(async parseResult =>
            await AddAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                new ManagedFileRequest(
                    selectorKind,
                    parseResult.GetValue(pathArgument),
                    parseResult.GetValue(targetOption),
                    parseResult.GetValue(strategyOption),
                    parseResult.GetValue(templateOption),
                    parseResult.GetValue(templateFormatOption),
                    parseResult.GetValue(conditionOption),
                    parseResult.GetValue(sourceOption),
                    parseResult.GetValue(excludeOption) ?? [],
                    parseResult.GetValue(flattenOption)
                )
            )
        );
        return command;
    }

    private async Task<int> AddAsync(string workspace, ManagedFileRequest request)
    {
        var prepared = PrepareSelector(workspace, request);
        if (prepared.Value is not { } values)
        {
            return context.Console.Fail(prepared.Error);
        }

        var result = await context.UpdateManifestAsync(workspace, manifest =>
            AddSelector(manifest, values)
        );
        if (
            !result.IsSuccess
            && request.SourceAlias is { } missingAlias
            && result.Error?.Contains("is not declared", StringComparison.Ordinal) is true
        )
        {
            var exitCode = context.Console.Fail(result.Error);
            context.RenderNextSteps(NextStepContext.UnknownPackSourceAlias, missingAlias);
            return exitCode;
        }

        return context.ReportMutation(result, $"Added {request.SelectorKind} '{values.Selector}'.");
    }

    private ManifestOperationResult<ManagedSelectorValues> PrepareSelector(
        string workspace,
        ManagedFileRequest request
    )
    {
        var selector = NormalizeManagedSelector(workspace, request);
        if (selector.Value is not { } normalizedSelector)
        {
            return ManifestOperationResult<ManagedSelectorValues>.Failure(
                selector.Error ?? "Unable to normalize managed selector."
            );
        }

        var targetValue = request.RawTarget
            ?? (
                string.Equals(request.SelectorKind, "glob", StringComparison.Ordinal)
                    ? DeriveGlobTarget(normalizedSelector)
                    : normalizedSelector
            );
        if (targetValue is null)
        {
            return ManifestOperationResult<ManagedSelectorValues>.Failure(
                "Glob target cannot be inferred; provide '--target'."
            );
        }

        var target = ProjectPath.NormalizeProjectRelativePath(
            context.FileSystem,
            workspace,
            targetValue
        );
        var strategy = ParseStrategy(request.RawStrategy);
        if (target.Value is not { } normalizedTarget || strategy.Value is not { } parsedStrategy)
        {
            return ManifestOperationResult<ManagedSelectorValues>.Failure(
                target.Error ?? strategy.Error ?? "Unable to prepare managed selector."
            );
        }

        var exclusions = NormalizeExclusions(request.Exclusions);
        if (exclusions.Value is not { } normalizedExclusions)
        {
            return ManifestOperationResult<ManagedSelectorValues>.Failure(
                exclusions.Error ?? "Unable to normalize exclusions."
            );
        }

        return ManifestOperationResult<ManagedSelectorValues>.Success(
            new(
                request.SelectorKind,
                normalizedSelector,
                normalizedTarget,
                parsedStrategy,
                request.Template,
                request.TemplateFormat,
                request.Condition,
                request.SourceAlias,
                normalizedExclusions,
                request.Flatten
            )
        );
    }

    private ManifestOperationResult<string> NormalizeManagedSelector(
        string workspace,
        ManagedFileRequest request
    )
    {
        if (request.RawPath is null)
        {
            return ManifestOperationResult<string>.Failure(
                $"A {request.SelectorKind} path is required."
            );
        }

        if (
            request.Flatten && string.Equals(request.SelectorKind, "file", StringComparison.Ordinal)
        )
        {
            return ManifestOperationResult<string>.Failure(
                "'--flatten' applies to directory and glob selectors only."
            );
        }

        if (
            request.Exclusions.Count > 0
            && string.Equals(request.SelectorKind, "file", StringComparison.Ordinal)
        )
        {
            return ManifestOperationResult<string>.Failure(
                "'--exclude' applies to directory and glob selectors only."
            );
        }

        var selector = request.SourceAlias is null
            ? NormalizeSelector(workspace, request.SelectorKind, request.RawPath)
            : NormalizeExternalSelector(request.SelectorKind, request.RawPath);
        return selector.Value is { } normalizedSelector
            ? ManifestOperationResult<string>.Success(normalizedSelector)
            : ManifestOperationResult<string>.Failure(
                selector.Error ?? "Unable to normalize managed selector."
            );
    }

    private ManifestOperationResult<string> NormalizeSelector(
        string workspace,
        string kind,
        string value
    )
    {
        if (!string.Equals(kind, "glob", StringComparison.Ordinal))
        {
            return ProjectPath.NormalizeProjectRelativePath(context.FileSystem, workspace, value);
        }

        var normalized = ProjectPath.Normalize(value);
        var invalid =
            normalized.Length == 0
            || normalized.StartsWith('/')
            || (normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':')
            || normalized.Split('/').Contains("..", StringComparer.Ordinal);
        return invalid
            ? ManifestOperationResult<string>.Failure(
                "Glob must be a non-empty pattern relative to the pack directory."
            )
            : ManifestOperationResult<string>.Success(normalized);
    }

    private static string? AddSelector(PackManifest manifest, ManagedSelectorValues values)
    {
        if (values.SourceAlias is { } alias && !manifest.Sources.ContainsKey(alias))
        {
            return $"Pack source alias '{alias}' is not declared. Run 'luna pack add source git {alias} <repository-url> --ref <ref>' first.";
        }

        var selectorAlreadyExists = manifest.ManagedFiles.Any(file =>
            string.Equals(GetSelector(file), values.Selector, StringComparison.Ordinal)
            && string.Equals(
                GetSelectorSourceAlias(file),
                values.SourceAlias,
                StringComparison.Ordinal
            )
        );
        if (selectorAlreadyExists)
        {
            return $"Managed selector '{values.Selector}' already exists.";
        }

        var managedFile = new PackManifest.PackManagedFile
        {
            Target = values.Target,
            Strategy = values.Strategy,
            Template = values.Template,
            TemplateFormat = values.TemplateFormat,
            Condition = values.Condition,
            Exclude = [.. values.Exclusions],
            Flatten = values.Flatten,
        };
        SetSelector(managedFile, values.SelectorKind, values.Selector, values.SourceAlias);
        manifest.ManagedFiles.Add(managedFile);
        return null;
    }

    private static ManifestOperationResult<IReadOnlyList<string>> NormalizeExclusions(
        IReadOnlyList<string> exclusions
    )
    {
        var normalizedExclusions = new List<string>(exclusions.Count);
        foreach (var exclusion in exclusions)
        {
            var normalized = ProjectPath.Normalize(exclusion);
            var invalid =
                normalized.Length == 0
                || normalized.StartsWith('/')
                || normalized.Split('/').Contains("..", StringComparer.Ordinal);
            if (invalid)
            {
                return ManifestOperationResult<IReadOnlyList<string>>.Failure(
                    $"Exclusion '{exclusion}' must be a non-empty relative pattern."
                );
            }

            normalizedExclusions.Add(normalized);
        }

        return ManifestOperationResult<IReadOnlyList<string>>.Success(normalizedExclusions);
    }

    private static string? DeriveGlobTarget(string glob)
    {
        var segments = glob.Split('/');
        var fixedSegments = segments.TakeWhile(segment =>
            !segment.Contains('*') && !segment.Contains('?') && !segment.Contains('[')
        );
        var target = string.Join('/', fixedSegments);
        return target.Length == 0 ? null : target;
    }

    private static ManifestOperationResult<PackManifest.PackManagedFileStrategy> ParseStrategy(
        string? value
    )
    {
        if (value is null)
        {
            return ManifestOperationResult<PackManifest.PackManagedFileStrategy>.Success(
                PackManifest.PackManagedFileStrategy.CopyOverwrite
            );
        }

        var parts = value.Split(':', 2);
        if (parts.Length != 2 || !ManagedFileStrategies.Default.TryGet(parts[0], parts[1], out _))
        {
            return ManifestOperationResult<PackManifest.PackManagedFileStrategy>.Failure(
                "Strategy must use <type>:<method>."
            );
        }

        return ManifestOperationResult<PackManifest.PackManagedFileStrategy>.Success(
            new PackManifest.PackManagedFileStrategy { Type = parts[0], Method = parts[1] }
        );
    }

    private static string? GetSelector(PackManifest.PackManagedFile file) =>
        PackManagedFileSelector.Create(file).Value?.Value
        ?? file.Path
        ?? file.Source
        ?? file.Directory
        ?? file.Glob;

    private static string? GetSelectorSourceAlias(PackManifest.PackManagedFile file) =>
        PackManagedFileSelector.Create(file).Value?.SourceAlias;

    private static void SetSelector(
        PackManifest.PackManagedFile file,
        string kind,
        string selector,
        string? sourceAlias
    )
    {
        file.Source = sourceAlias;
        switch (kind)
        {
            case "file":
                file.Path = selector;
                break;
            case "directory":
                file.Directory = selector;
                break;
            case "glob":
                file.Glob = selector;
                break;
        }
    }

    private static ManifestOperationResult<string> NormalizeExternalSelector(
        string kind,
        string value
    )
    {
        var normalized = ProjectPath.Normalize(value);
        var invalid =
            normalized.Length == 0
            || normalized.StartsWith('/')
            || normalized.Split('/').Contains("..", StringComparer.Ordinal)
            || (
                normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':'
            );
        return invalid
            ? ManifestOperationResult<string>.Failure(
                $"A {kind} selector must be a non-empty path relative to the external source root."
            )
            : ManifestOperationResult<string>.Success(normalized);
    }

    private sealed record ManagedFileRequest(
        string SelectorKind,
        string? RawPath,
        string? RawTarget,
        string? RawStrategy,
        bool Template,
        string? TemplateFormat,
        string? Condition,
        string? SourceAlias,
        IReadOnlyList<string> Exclusions,
        bool Flatten
    );

    private sealed record ManagedSelectorValues(
        string SelectorKind,
        string Selector,
        string Target,
        PackManifest.PackManagedFileStrategy Strategy,
        bool Template,
        string? TemplateFormat,
        string? Condition,
        string? SourceAlias,
        IReadOnlyList<string> Exclusions,
        bool Flatten
    );
}
