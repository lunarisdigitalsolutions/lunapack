using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Local;

internal sealed class LocalProjectSourcePolicyProvider : IProjectSourcePolicyProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Local;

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

    public string FormatLocation(ProjectPolicySource source) => $"local:{source.Location}";

    public bool IsCanonicalSubject(string subject)
    {
        if (!subject.StartsWith("local:", StringComparison.Ordinal))
        {
            return false;
        }

        var path = subject["local:".Length..];
        var normalized = SourceIdentityNormalizer.NormalizeLocalSourcePath(path);
        return normalized.Value is { } canonical
            && string.Equals(subject, $"local:{canonical}", StringComparison.Ordinal);
    }

    public ProjectPolicy.SourceSelector NormalizeStoredSelector(
        ProjectPolicy.SourceSelector selector
    )
    {
        var path = SourceIdentityNormalizer.NormalizeLocalSourcePath(selector.Path);
        return path.Value is { } normalizedPath
            ? selector with
            {
                Path = normalizedPath,
            }
            : selector with
            {
                Path = ProjectPath.NormalizeOptional(selector.Path),
            };
    }

    public ManifestOperationResult<NormalizedPolicySelector> NormalizeSelector(
        ProjectPolicy.SourceSelector selector
    )
    {
        if (selector.Path is null)
        {
            return ManifestOperationResult<NormalizedPolicySelector>.Success(new(null, null));
        }

        var normalized = SourceIdentityNormalizer.NormalizeLocalSourcePath(selector.Path);
        return normalized.Value is { } path
            ? ManifestOperationResult<NormalizedPolicySelector>.Success(new(path, null))
            : ManifestOperationResult<NormalizedPolicySelector>.Failure(
                normalized.Error ?? "Unable to normalize project policy local source path."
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
}
