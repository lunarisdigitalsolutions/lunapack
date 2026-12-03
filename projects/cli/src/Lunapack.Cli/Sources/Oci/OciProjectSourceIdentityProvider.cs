using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciProjectSourceIdentityProvider : IProjectSourceIdentityProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public ManifestOperationResult<SourceFingerprint> CreateFingerprint(
        ProjectConfiguration.Source source
    ) =>
        source is ProjectConfiguration.OciSource oci
            ? SourceIdentityNormalizer.CreateOci(oci.Url, oci.Path)
            : UnsupportedSource();

    public ManifestOperationResult<SourceFingerprint> CreateFingerprint(
        ConfiguredSourceIdentity identity
    ) => SourceIdentityNormalizer.CreateOci(identity.Url ?? string.Empty, identity.Path);

    public ConfiguredSourceIdentity CreateIdentity(ProjectConfiguration.Source source)
    {
        var oci = RequireOci(source);
        return ConfiguredSourceIdentity.CreateOci(oci.Url, oci.Path);
    }

    public string FormatFingerprint(SourceFingerprint fingerprint) =>
        $"{fingerprint.Type}:{fingerprint.Identity}#{fingerprint.Path}";

    public ManifestOperationResult<ConfiguredSourceIdentity> CreateIdentityForIgnore(
        IFileSystem fileSystem,
        string canonicalProjectDirectory,
        ProjectConfiguration.Source source
    ) => ManifestOperationResult<ConfiguredSourceIdentity>.Success(CreateIdentity(source));

    public ManifestOperationResult<ConfiguredSourceIdentity> CreateIdentityForTrust(
        IFileSystem fileSystem,
        string projectDirectory,
        ProjectConfiguration.Source source
    ) => ManifestOperationResult<ConfiguredSourceIdentity>.Success(CreateIdentity(source));

    public ProjectConfiguration.Source Normalize(ProjectConfiguration.Source source)
    {
        var oci = RequireOci(source);
        var location = SourceIdentityNormalizer.NormalizeOciLocation(oci.Url, oci.Path);
        return location.Value is { } normalized
            ? oci with
            {
                Url = normalized.Url,
                Path = normalized.Path,
                Username = oci.Username?.Trim(),
            }
            : oci;
    }

    public ManifestOperationResult<ConfiguredSourceIdentity> ResolveIdentityForTrust(
        IFileSystem fileSystem,
        string projectDirectory,
        ConfiguredSourceIdentity identity
    ) => ManifestOperationResult<ConfiguredSourceIdentity>.Success(identity);

    private static ProjectConfiguration.OciSource RequireOci(ProjectConfiguration.Source source) =>
        source as ProjectConfiguration.OciSource
        ?? throw new ArgumentException("An OCI source is required.", nameof(source));

    private static ManifestOperationResult<SourceFingerprint> UnsupportedSource() =>
        ManifestOperationResult<SourceFingerprint>.Failure("Unsupported configured source type.");
}
