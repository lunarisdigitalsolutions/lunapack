using System.CommandLine;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Sources.Commands;

internal sealed class GitSourceAddCommandProvider(
    IFileSystem fileSystem,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    SourceConfigurationService configurationService,
    CliConsole console,
    GitTransportPolicy transportPolicy,
    GitRefResolver? gitRefResolver = null
) : ISourceAddCommandProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Git;

    public IReadOnlyList<Command> CreateCommands(
        string projectDirectory,
        Option<string?> workspaceOption,
        Argument<string> sourceNameArgument
    )
    {
        var gitRefOption = new Option<string?>("--ref", "-r")
        {
            Description = "Branch or commit SHA to resolve.",
        };
        var gitPathOption = new Option<string?>("--path", "-p")
        {
            Description = "Repository-relative path to search for packs.",
        };
        return
        [
            CreateGitCommand(
                projectDirectory,
                workspaceOption,
                sourceNameArgument,
                gitRefOption,
                gitPathOption
            ),
            CreateGitHubCommand(
                projectDirectory,
                workspaceOption,
                sourceNameArgument,
                gitRefOption,
                gitPathOption
            ),
        ];
    }

    private Command CreateGitCommand(
        string projectDirectory,
        Option<string?> workspaceOption,
        Argument<string> sourceNameArgument,
        Option<string?> gitRefOption,
        Option<string?> gitPathOption
    )
    {
        var repositoryUrlArgument = new Argument<string>("repository-url")
        {
            Description = "URL of a Git repository containing pack manifests.",
        };
        var command = new Command("git", "Add a Git pack source.")
        {
            sourceNameArgument,
            repositoryUrlArgument,
            gitRefOption,
            gitPathOption,
        };
        command.SetAction(async parseResult =>
        {
            var name = parseResult.GetValue(sourceNameArgument);
            var repositoryUrl = parseResult.GetValue(repositoryUrlArgument);
            return name is null || repositoryUrl is null
                ? console.Fail("A source name and Git repository URL are required.")
                : await AddAsync(
                    workspaceDirectoryResolver.Resolve(
                        projectDirectory,
                        parseResult.GetValue(workspaceOption)
                    ),
                    name,
                    repositoryUrl,
                    parseResult.GetValue(gitRefOption),
                    parseResult.GetValue(gitPathOption)
                );
        });
        return command;
    }

    private Command CreateGitHubCommand(
        string projectDirectory,
        Option<string?> workspaceOption,
        Argument<string> sourceNameArgument,
        Option<string?> gitRefOption,
        Option<string?> gitPathOption
    )
    {
        var repositoryArgument = new Argument<string>("organization/repository")
        {
            Description = "GitHub repository coordinate containing pack manifests.",
        };
        var command = new Command("github", "Add a GitHub pack source.")
        {
            sourceNameArgument,
            repositoryArgument,
            gitRefOption,
            gitPathOption,
        };
        command.SetAction(async parseResult =>
        {
            var name = parseResult.GetValue(sourceNameArgument);
            var repository = parseResult.GetValue(repositoryArgument);
            if (
                name is null
                || repository is null
                || !GitHubShorthand.TryCreateUrl(repository, out var repositoryUrl)
            )
            {
                return console.Fail(
                    "A GitHub repository must use the organization/repository format."
                );
            }

            if (string.IsNullOrWhiteSpace(parseResult.GetValue(gitRefOption)))
            {
                return console.Fail("GitHub sources require an explicit --ref.");
            }

            return await AddAsync(
                workspaceDirectoryResolver.Resolve(
                    projectDirectory,
                    parseResult.GetValue(workspaceOption)
                ),
                name,
                repositoryUrl,
                parseResult.GetValue(gitRefOption),
                parseResult.GetValue(gitPathOption)
            );
        });
        return command;
    }

    private async Task<int> AddAsync(
        string projectDirectory,
        string name,
        string repositoryUrl,
        string? gitRef,
        string? repositoryPath
    )
    {
        var candidate = await CreateSourceAsync(
            projectDirectory,
            name,
            repositoryUrl,
            gitRef,
            repositoryPath
        );
        return candidate.Value is { } source
            ? await configurationService.AddAsync(
                projectDirectory,
                source,
                $"Git source '{repositoryUrl}'"
            )
            : console.Fail(candidate.Error);
    }

    private async Task<ManifestOperationResult<ProjectConfiguration.GitSource>> CreateSourceAsync(
        string projectDirectory,
        string name,
        string repositoryUrl,
        string? gitRef,
        string? repositoryPath
    )
    {
        if (string.IsNullOrEmpty(name))
        {
            return ManifestOperationResult<ProjectConfiguration.GitSource>.Failure(
                "A source name is required."
            );
        }

        if (string.IsNullOrWhiteSpace(repositoryUrl))
        {
            return ManifestOperationResult<ProjectConfiguration.GitSource>.Failure(
                "A Git repository URL is required."
            );
        }

        var normalizedRepositoryPath = ProjectPath.NormalizeOptional(repositoryPath)?.Trim('/');
        if (!IsSafeRepositoryPath(normalizedRepositoryPath))
        {
            return ManifestOperationResult<ProjectConfiguration.GitSource>.Failure(
                "Git source paths must be repository-relative and must not contain '..'."
            );
        }

        var repository = SourceIdentityNormalizer.NormalizeRepository(repositoryUrl);
        if (!repository.IsSuccess)
        {
            return ManifestOperationResult<ProjectConfiguration.GitSource>.Failure(
                repository.Error ?? "The Git repository URL is invalid."
            );
        }

        var authorization = await transportPolicy.AuthorizeAsync(
            projectDirectory,
            repositoryUrl,
            name
        );
        if (!authorization.IsSuccess)
        {
            return ManifestOperationResult<ProjectConfiguration.GitSource>.Failure(
                authorization.Error ?? $"Unable to authorize Git source '{name}'."
            );
        }

        var canonicalRef = await CanonicalizeRefAsync(
            repositoryUrl,
            gitRef,
            authorization.Value,
            name
        );
        return canonicalRef.IsSuccess
            ? ManifestOperationResult<ProjectConfiguration.GitSource>.Success(
                new ProjectConfiguration.GitSource
                {
                    Name = name,
                    Url = repositoryUrl.Trim(),
                    Ref = canonicalRef.Value,
                    Path = string.IsNullOrEmpty(normalizedRepositoryPath)
                        ? null
                        : normalizedRepositoryPath,
                }
            )
            : ManifestOperationResult<ProjectConfiguration.GitSource>.Failure(
                canonicalRef.Error ?? "The Git ref is invalid."
            );
    }

    private async Task<ManifestOperationResult<string?>> CanonicalizeRefAsync(
        string repositoryUrl,
        string? gitRef,
        GitTransportMode transportMode,
        string sourceName
    )
    {
        if (string.IsNullOrWhiteSpace(gitRef))
        {
            return ManifestOperationResult<string?>.Success(null);
        }

        if (gitRefResolver is null)
        {
            return ManifestOperationResult<string?>.Success(gitRef.Trim());
        }

        var canonicalRef = await gitRefResolver.ResolveCanonicalRefAsync(
            repositoryUrl,
            gitRef,
            timeout: null,
            CancellationToken.None,
            transportMode,
            sourceName
        );
        return canonicalRef.Value is { } resolved
            ? ManifestOperationResult<string?>.Success(resolved.CanonicalRef)
            : ManifestOperationResult<string?>.Failure(
                canonicalRef.Error ?? $"Unable to canonicalize Git ref '{gitRef}'."
            );
    }

    private bool IsSafeRepositoryPath(string? path) =>
        path is null
        || (
            !fileSystem.Path.IsPathRooted(path)
            && path.Split(['/', '\\'])
                .All(segment => !string.Equals(segment, "..", StringComparison.Ordinal))
        );
}
