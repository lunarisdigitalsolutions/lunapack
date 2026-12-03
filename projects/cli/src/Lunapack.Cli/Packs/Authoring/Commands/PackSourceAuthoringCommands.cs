using System.CommandLine;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.Authoring.Commands;

internal sealed class PackSourceAuthoringCommands(PackAuthoringCommandContext context)
{
    public Command CreateAddCommand(string projectDirectory, Option<string?> workspaceOption) =>
        new("source", "Add a pack-defined Git source alias.")
        {
            CreateVariantCommand("git", projectDirectory, workspaceOption),
            CreateVariantCommand("github", projectDirectory, workspaceOption),
        };

    public Command CreateRemoveCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var nameArgument = new Argument<string>("name")
        {
            Description = "Pack-local source alias.",
        };
        var command = new Command("source", "Remove a pack-defined Git source alias.")
        {
            nameArgument,
        };
        command.SetAction(async parseResult =>
        {
            var alias = parseResult.GetValue(nameArgument);
            if (string.IsNullOrWhiteSpace(alias))
            {
                return context.Console.Fail("A pack source alias is required.");
            }

            var result = await context.UpdateManifestAsync(
                context.ResolveWorkspace(parseResult, projectDirectory, workspaceOption),
                manifest => RemovePackSource(manifest, alias)
            );
            return context.ReportMutation(result, $"Removed pack source '{alias}'.");
        });
        return command;
    }

    private Command CreateVariantCommand(
        string variant,
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var nameArgument = new Argument<string>("name")
        {
            Description = "Pack-local source alias.",
        };
        var locationArgument = new Argument<string>(
            string.Equals(variant, "github", StringComparison.Ordinal)
                ? "owner/repository"
                : "repository-url"
        )
        {
            Description = string.Equals(variant, "github", StringComparison.Ordinal)
                ? "GitHub repository in owner/repository form."
                : "Git repository URL.",
        };
        var refOption = new Option<string?>("--ref", "-r") { Description = "Branch or tag." };
        var pathOption = new Option<string?>("--path", "-p")
        {
            Description = "Repository-relative base path.",
        };
        var descriptionOption = new Option<string?>("--description", "-d")
        {
            Description = "Source description.",
        };
        var manifestOption = new Option<string?>("--manifest")
        {
            Description = "Directory that contains the pack manifest.",
        };
        var command = new Command(variant, $"Add a pack-defined {variant} source.")
        {
            nameArgument,
            locationArgument,
            refOption,
            pathOption,
            descriptionOption,
            manifestOption,
        };
        command.SetAction(async parseResult =>
        {
            var workspace = context.ResolveWorkspace(
                parseResult,
                projectDirectory,
                workspaceOption
            );
            var manifestDirectory = parseResult.GetValue(manifestOption);
            return await AddAsync(
                workspace,
                string.IsNullOrWhiteSpace(manifestDirectory)
                    ? workspace
                    : context.FileSystem.Path.GetFullPath(manifestDirectory, workspace),
                variant,
                parseResult.GetValue(nameArgument),
                parseResult.GetValue(locationArgument),
                parseResult.GetValue(refOption),
                parseResult.GetValue(pathOption),
                parseResult.GetValue(descriptionOption)
            );
        });
        return command;
    }

    private async Task<int> AddAsync(
        string projectDirectory,
        string manifestDirectory,
        string variant,
        string? alias,
        string? location,
        string? gitRef,
        string? basePath,
        string? description
    )
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            return context.Console.Fail("A pack source alias is required.");
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            return context.Console.Fail("A repository location is required.");
        }

        if (string.IsNullOrWhiteSpace(gitRef))
        {
            return context.Console.Fail(
                $"A ref is required. Run 'luna pack add source {variant} {alias} {location} --ref <ref>'."
            );
        }

        var repositoryUrl = location;
        var isInvalidGitHubRepository =
            string.Equals(variant, "github", StringComparison.Ordinal)
            && !GitHubShorthand.TryCreateUrl(location, out repositoryUrl);
        if (isInvalidGitHubRepository)
        {
            return context.Console.Fail(
                "A GitHub repository must use the organization/repository format."
            );
        }

        var normalizedPath = SourceIdentityNormalizer.NormalizeBasePath(basePath);
        if (!normalizedPath.IsSuccess)
        {
            return context.Console.Fail(normalizedPath.Error);
        }

        var fingerprint = SourceIdentityNormalizer.CreateGit(repositoryUrl, gitRef, basePath);
        if (!fingerprint.IsSuccess)
        {
            return context.Console.Fail(fingerprint.Error);
        }

        var authorization = await context.TransportPolicy.AuthorizeAsync(
            projectDirectory,
            repositoryUrl,
            alias
        );
        if (!authorization.IsSuccess)
        {
            return context.Console.Fail(
                authorization.Error ?? $"Unable to authorize pack source '{alias}'."
            );
        }

        var canonicalRef = await CanonicalizeRefAsync(
            repositoryUrl,
            gitRef,
            authorization.Value,
            alias
        );
        if (canonicalRef.Value is not { } resolvedRef)
        {
            return context.Console.Fail(canonicalRef.Error);
        }

        var packPath = ProjectPath.NormalizeOptional(basePath)?.Trim('/');
        var result = await context.UpdateManifestAsync(
            manifestDirectory,
            manifest =>
                AddPackSource(manifest, alias, repositoryUrl, resolvedRef, packPath, description)
        );
        return context.ReportMutation(
            result,
            $"Added pack source '{alias}'.",
            NextStepContext.PackSourceAdded,
            alias
        );
    }

    private async Task<ManifestOperationResult<string>> CanonicalizeRefAsync(
        string repositoryUrl,
        string gitRef,
        GitTransportMode transportMode,
        string sourceName
    )
    {
        if (context.GitRefResolver is null)
        {
            return ManifestOperationResult<string>.Success(gitRef.Trim());
        }

        var canonicalRef = await context.GitRefResolver.ResolveCanonicalRefAsync(
            repositoryUrl,
            gitRef,
            timeout: null,
            CancellationToken.None,
            transportMode,
            sourceName
        );
        return canonicalRef.Value is { } resolved
            ? ManifestOperationResult<string>.Success(resolved.CanonicalRef)
            : ManifestOperationResult<string>.Failure(
                canonicalRef.Error ?? $"Unable to canonicalize Git ref '{gitRef}'."
            );
    }

    private static string? AddPackSource(
        PackManifest manifest,
        string alias,
        string repositoryUrl,
        string resolvedRef,
        string? packPath,
        string? description
    )
    {
        if (manifest.Sources.ContainsKey(alias))
        {
            return $"Pack source alias '{alias}' already exists.";
        }

        manifest.Sources[alias] = new PackManifest.PackSource
        {
            Type = "git",
            Url = repositoryUrl.Trim(),
            Ref = resolvedRef,
            Path = string.IsNullOrEmpty(packPath) ? null : packPath,
            Description = description,
        };
        return null;
    }

    private static string? RemovePackSource(PackManifest manifest, string alias)
    {
        if (!manifest.Sources.ContainsKey(alias))
        {
            return $"Pack source alias '{alias}' is not declared.";
        }

        var references = manifest.ManagedFiles.Count(file =>
            string.Equals(
                PackManagedFileSelector.Create(file).Value?.SourceAlias,
                alias,
                StringComparison.Ordinal
            )
        );
        if (references > 0)
        {
            return $"Pack source alias '{alias}' is referenced by {references} managed file(s).";
        }

        manifest.Sources.Remove(alias);
        return null;
    }
}
