using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciProjectSourcePolicyProvider : IProjectSourcePolicyProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public ManifestOperationResult<ProjectPolicySource> Create(
        ProjectConfiguration.Source source,
        string origin,
        string? effectiveRef
    ) => Create(SourceIdentityNormalizer.Create(source), origin);

    public ManifestOperationResult<ProjectPolicySource> Create(
        ConfiguredSourceIdentity identity,
        string origin,
        string? effectiveRef
    ) => Create(SourceIdentityNormalizer.Create(identity), origin);

    public string FormatLocation(ProjectPolicySource source) =>
        $"oci:{source.Location}#{PathOrRoot(source)}";

    public bool IsCanonicalSubject(string subject)
    {
        const string prefix = "oci:";
        if (!subject.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var pathSeparator = subject.IndexOf('#', prefix.Length);
        if (
            pathSeparator <= prefix.Length
            || subject.IndexOf('#', pathSeparator + 1) >= 0
            || pathSeparator + 1 >= subject.Length
        )
        {
            return false;
        }

        var origin = subject[prefix.Length..pathSeparator];
        var encodedPath = subject[(pathSeparator + 1)..];
        var repositoryPath = string.Equals(encodedPath, "/", StringComparison.Ordinal)
            ? null
            : encodedPath;
        var normalized = SourceIdentityNormalizer.NormalizeOciLocation(origin, repositoryPath);
        return normalized.Value is { } location
            && string.Equals(
                subject,
                $"oci:{location.Url}#{location.Path ?? "/"}",
                StringComparison.Ordinal
            );
    }

    public ProjectPolicy.SourceSelector NormalizeStoredSelector(
        ProjectPolicy.SourceSelector selector
    )
    {
        if (selector.Url is { } url)
        {
            var location = SourceIdentityNormalizer.NormalizeOciLocation(url, selector.Path);
            if (location.Value is { } normalized)
            {
                return selector with { Path = normalized.Path, Url = normalized.Url };
            }
        }

        var path = SourceIdentityNormalizer.NormalizeOciRepositoryPath(selector.Path);
        return path.Value is { } normalizedPath
            ? selector with
            {
                Path = normalizedPath,
            }
            : selector;
    }

    public ManifestOperationResult<NormalizedPolicySelector> NormalizeSelector(
        ProjectPolicy.SourceSelector selector
    )
    {
        if (selector.Url is { } url)
        {
            var location = SourceIdentityNormalizer.NormalizeOciLocation(url, selector.Path);
            return location.Value is { } normalized
                ? ManifestOperationResult<NormalizedPolicySelector>.Success(
                    new NormalizedPolicySelector(normalized.Url, normalized.Path)
                )
                : ManifestOperationResult<NormalizedPolicySelector>.Failure(
                    location.Error ?? "Unable to normalize project policy OCI location."
                );
        }

        var normalizedPath = SourceIdentityNormalizer.NormalizeOciRepositoryPath(selector.Path);
        return normalizedPath.Value is { } path
            ? ManifestOperationResult<NormalizedPolicySelector>.Success(
                new NormalizedPolicySelector(null, path)
            )
            : ManifestOperationResult<NormalizedPolicySelector>.Failure(
                normalizedPath.Error ?? "Unable to normalize project policy OCI path."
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
}
