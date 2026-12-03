using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitProjectSourcePolicyProvider : IProjectSourcePolicyProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Git;

    public ManifestOperationResult<ProjectPolicySource> Create(
        ProjectConfiguration.Source source,
        string origin,
        string? effectiveRef
    )
    {
        var git =
            source as ProjectConfiguration.GitSource
            ?? throw new ArgumentException("A Git source is required.", nameof(source));
        return Create(
            SourceIdentityNormalizer.CreateGit(git.Url, effectiveRef ?? git.Ref, git.Path),
            origin
        );
    }

    public ManifestOperationResult<ProjectPolicySource> Create(
        ConfiguredSourceIdentity identity,
        string origin,
        string? effectiveRef
    ) =>
        Create(
            SourceIdentityNormalizer.CreateGit(
                identity.Url ?? string.Empty,
                effectiveRef ?? identity.Ref,
                identity.Path
            ),
            origin
        );

    public string FormatLocation(ProjectPolicySource source) =>
        $"git:{source.Location}#{PathOrRoot(source)}";

    public bool IsCanonicalSubject(string subject)
    {
        const string prefix = "git:";
        if (!subject.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var pathSeparator = subject.IndexOf('#', prefix.Length);
        if (pathSeparator <= prefix.Length)
        {
            return false;
        }

        var repository = subject[prefix.Length..pathSeparator];
        var path = subject[(pathSeparator + 1)..];
        if (!path.StartsWith('/') || subject.IndexOf('#', pathSeparator + 1) >= 0)
        {
            return false;
        }

        var normalizedRepository = repository.StartsWith("file://", StringComparison.Ordinal)
            ? NormalizeFileRepository(repository)
            : SourceIdentityNormalizer.NormalizeRepository($"https://{repository}");
        var normalizedPath = SourceIdentityNormalizer.NormalizeBasePath(path[1..]);
        if (
            normalizedRepository.Value is not { } canonicalRepository
            || normalizedPath.Value is not { } canonicalPath
        )
        {
            return false;
        }

        return string.Equals(
            subject,
            $"git:{canonicalRepository}#{canonicalPath}",
            StringComparison.Ordinal
        );
    }

    public ProjectPolicy.SourceSelector NormalizeStoredSelector(
        ProjectPolicy.SourceSelector selector
    ) => selector with { Path = ProjectPath.NormalizeOptional(selector.Path) };

    public ManifestOperationResult<NormalizedPolicySelector> NormalizeSelector(
        ProjectPolicy.SourceSelector selector
    )
    {
        string? repository = null;
        if (selector.Url is not null)
        {
            var normalizedRepository = SourceIdentityNormalizer.NormalizeRepository(selector.Url);
            if (normalizedRepository.Value is not { } location)
            {
                return ManifestOperationResult<NormalizedPolicySelector>.Failure(
                    normalizedRepository.Error ?? "Unable to normalize project policy Git URL."
                );
            }

            repository = location;
        }

        string? path = null;
        if (selector.Path is not null)
        {
            var normalizedPath = SourceIdentityNormalizer.NormalizeBasePath(selector.Path);
            if (normalizedPath.Value is not { } locationPath)
            {
                return ManifestOperationResult<NormalizedPolicySelector>.Failure(
                    normalizedPath.Error ?? "Unable to normalize project policy Git path."
                );
            }

            path = locationPath;
        }

        return ManifestOperationResult<NormalizedPolicySelector>.Success(
            new NormalizedPolicySelector(repository, path)
        );
    }

    private static ManifestOperationResult<ProjectPolicySource> Create(
        ManifestOperationResult<SourceFingerprint> fingerprint,
        string origin
    ) =>
        fingerprint.Value is { } normalized
            ? ManifestOperationResult<ProjectPolicySource>.Success(
                ProjectPolicySource.FromFingerprint(normalized, origin)
            )
            : ManifestOperationResult<ProjectPolicySource>.Failure(
                fingerprint.Error ?? $"Unable to normalize policy source '{origin}'."
            );

    private static string PathOrRoot(ProjectPolicySource source) =>
        string.IsNullOrEmpty(source.Path) ? "/" : source.Path;

    private static ManifestOperationResult<string> NormalizeFileRepository(string repository)
    {
        var path = repository["file://".Length..];
        var normalized = SourceIdentityNormalizer.NormalizeLocalSourcePath(path);
        return normalized.Value is { } canonical
            ? ManifestOperationResult<string>.Success($"file://{canonical}")
            : ManifestOperationResult<string>.Failure(
                normalized.Error ?? "Git file repository path is invalid."
            );
    }
}
