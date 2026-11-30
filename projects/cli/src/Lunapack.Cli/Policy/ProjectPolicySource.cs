using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Policy;

internal sealed record ProjectPolicySource(
    string Type,
    string Location,
    string? Path,
    string? Ref,
    string Origin
)
{
    public string LocationSubject =>
        Type switch
        {
            SourceFingerprint.LocalType => $"local:{Location}",
            SourceFingerprint.OciType => $"oci:{Location}#{PathOrRoot}",
            SourceFingerprint.GitType => $"git:{Location}#{PathOrRoot}",
            _ => $"{Type}:{Location}#{PathOrRoot}",
        };

    public string PinSubject =>
        $"git:{Location}@{(string.IsNullOrEmpty(Ref) ? "<remote-head>" : Ref)}#{PathOrRoot}";

    private string PathOrRoot => string.IsNullOrEmpty(Path) ? "/" : Path;

    public static ManifestOperationResult<ProjectPolicySource> Create(
        ProjectConfiguration.Source source,
        string origin,
        string? effectiveRef = null
    )
    {
        var fingerprint = source is ProjectConfiguration.GitSource gitSource
            ? SourceIdentityNormalizer.CreateGit(
                gitSource.Url,
                effectiveRef ?? gitSource.Ref,
                gitSource.Path
            )
            : SourceIdentityNormalizer.Create(source);
        return fingerprint.Value is { } normalized
            ? ManifestOperationResult<ProjectPolicySource>.Success(
                FromFingerprint(normalized, origin)
            )
            : ManifestOperationResult<ProjectPolicySource>.Failure(
                fingerprint.Error ?? $"Unable to normalize policy source '{origin}'."
            );
    }

    public static ManifestOperationResult<ProjectPolicySource> Create(
        ConfiguredSourceIdentity sourceIdentity,
        string origin,
        string? effectiveRef = null
    )
    {
        var fingerprint = string.Equals(
            sourceIdentity.Type,
            SourceFingerprint.GitType,
            StringComparison.Ordinal
        )
            ? SourceIdentityNormalizer.CreateGit(
                sourceIdentity.Url ?? string.Empty,
                effectiveRef ?? sourceIdentity.Ref,
                sourceIdentity.Path
            )
            : SourceIdentityNormalizer.Create(sourceIdentity);
        return fingerprint.Value is { } normalized
            ? ManifestOperationResult<ProjectPolicySource>.Success(
                FromFingerprint(normalized, origin)
            )
            : ManifestOperationResult<ProjectPolicySource>.Failure(
                fingerprint.Error ?? $"Unable to normalize policy source identity '{origin}'."
            );
    }

    public static ManifestOperationResult<ProjectPolicySource> CreateFromExternalFingerprint(
        string fingerprint,
        string reference,
        string origin
    )
    {
        var normalizedRef = SourceIdentityNormalizer.NormalizeRef(reference);
        var marker = $"@{normalizedRef}#";
        var prefixLength = "git:".Length;
        var markerIndex = fingerprint.LastIndexOf(marker, StringComparison.Ordinal);
        if (
            !fingerprint.StartsWith("git:", StringComparison.Ordinal)
            || markerIndex < prefixLength
            || markerIndex + marker.Length >= fingerprint.Length
        )
        {
            return ManifestOperationResult<ProjectPolicySource>.Failure(
                $"External source fingerprint for '{origin}' is invalid."
            );
        }

        var path = fingerprint[(markerIndex + marker.Length)..];
        if (!path.StartsWith('/'))
        {
            return ManifestOperationResult<ProjectPolicySource>.Failure(
                $"External source fingerprint for '{origin}' has an invalid repository path."
            );
        }

        return ManifestOperationResult<ProjectPolicySource>.Success(
            new ProjectPolicySource(
                SourceFingerprint.GitType,
                fingerprint[prefixLength..markerIndex],
                path,
                normalizedRef,
                origin
            )
        );
    }

    private static ProjectPolicySource FromFingerprint(
        SourceFingerprint fingerprint,
        string origin
    ) => new(fingerprint.Type, fingerprint.Identity, fingerprint.Path, fingerprint.Ref, origin);
}
