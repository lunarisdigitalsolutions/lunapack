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
        ProjectSourceKindMap.TryParse(Type, out var kind)
            ? ProjectSourcePolicyProviders.Default.Get(kind).FormatLocation(this)
            : $"{Type}:{Location}#{PathOrRoot}";

    public string PinSubject => LocationSubject;

    private string PathOrRoot => string.IsNullOrEmpty(Path) ? "/" : Path;

    public static ManifestOperationResult<ProjectPolicySource> Create(
        ProjectConfiguration.Source source,
        string origin,
        string? effectiveRef = null
    )
    {
        return source.Kind is ProjectSourceKind.Unknown
            ? ManifestOperationResult<ProjectPolicySource>.Failure(
                $"Unable to normalize policy source '{origin}'."
            )
            : ProjectSourcePolicyProviders.Default.Get(source).Create(source, origin, effectiveRef);
    }

    public static ManifestOperationResult<ProjectPolicySource> Create(
        ConfiguredSourceIdentity sourceIdentity,
        string origin,
        string? effectiveRef = null
    )
    {
        return ProjectSourceKindMap.TryParse(sourceIdentity.Type, out var kind)
            ? ProjectSourcePolicyProviders
                .Default.Get(kind)
                .Create(sourceIdentity, origin, effectiveRef)
            : ManifestOperationResult<ProjectPolicySource>.Failure(
                $"Unable to normalize policy source identity '{origin}'."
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

    internal static ProjectPolicySource FromFingerprint(
        SourceFingerprint fingerprint,
        string origin
    ) => new(fingerprint.Type, fingerprint.Identity, fingerprint.Path, fingerprint.Ref, origin);
}
