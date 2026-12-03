using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Local;

internal sealed class LocalProjectSourceIdentityProvider : IProjectSourceIdentityProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Local;

    public ManifestOperationResult<SourceFingerprint> CreateFingerprint(
        ProjectConfiguration.Source source
    ) =>
        source is ProjectConfiguration.LocalSource local
            ? SourceIdentityNormalizer.CreateLocalSource(local.Path)
            : UnsupportedSource();

    public ManifestOperationResult<SourceFingerprint> CreateFingerprint(
        ConfiguredSourceIdentity identity
    ) => SourceIdentityNormalizer.CreateLocalSource(identity.Path);

    public ConfiguredSourceIdentity CreateIdentity(ProjectConfiguration.Source source)
    {
        var local = RequireLocal(source);
        return ConfiguredSourceIdentity.CreateLocal(local.Path);
    }

    public string FormatFingerprint(SourceFingerprint fingerprint) =>
        $"{fingerprint.Type}:{fingerprint.Identity}";

    public ManifestOperationResult<ConfiguredSourceIdentity> CreateIdentityForIgnore(
        IFileSystem fileSystem,
        string canonicalProjectDirectory,
        ProjectConfiguration.Source source
    )
    {
        var local = RequireLocal(source);
        try
        {
            return ManifestOperationResult<ConfiguredSourceIdentity>.Success(
                ConfiguredSourceIdentity.CreateLocal(
                    fileSystem.Path.GetFullPath(local.Path, canonicalProjectDirectory)
                )
            );
        }
        catch (Exception exception)
            when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return ManifestOperationResult<ConfiguredSourceIdentity>.Failure(
                $"Unable to identify local source '{local.Name}': {exception.Message}"
            );
        }
    }

    public ManifestOperationResult<ConfiguredSourceIdentity> CreateIdentityForTrust(
        IFileSystem fileSystem,
        string projectDirectory,
        ProjectConfiguration.Source source
    )
    {
        var local = RequireLocal(source);
        var sourceDirectory = fileSystem.Path.GetFullPath(local.Path, projectDirectory);
        var canonicalPath = CanonicalProjectPath.Resolve(fileSystem, sourceDirectory);
        return canonicalPath.Value is { } path
            ? ManifestOperationResult<ConfiguredSourceIdentity>.Success(
                ConfiguredSourceIdentity.CreateLocal(path)
            )
            : ManifestOperationResult<ConfiguredSourceIdentity>.Failure(
                canonicalPath.Error ?? $"Unable to resolve source '{local.Name}'."
            );
    }

    public ProjectConfiguration.Source Normalize(ProjectConfiguration.Source source) =>
        RequireLocal(source) with
        {
            Path = ProjectPath.Normalize(RequireLocal(source).Path),
        };

    public ManifestOperationResult<ConfiguredSourceIdentity> ResolveIdentityForTrust(
        IFileSystem fileSystem,
        string projectDirectory,
        ConfiguredSourceIdentity identity
    ) =>
        identity.Path is { } path
            ? CreateIdentityForTrust(
                fileSystem,
                projectDirectory,
                new ProjectConfiguration.LocalSource { Name = identity.Type, Path = path }
            )
            : ManifestOperationResult<ConfiguredSourceIdentity>.Success(identity);

    private static ProjectConfiguration.LocalSource RequireLocal(
        ProjectConfiguration.Source source
    ) =>
        source as ProjectConfiguration.LocalSource
        ?? throw new ArgumentException("A local source is required.", nameof(source));

    private static ManifestOperationResult<SourceFingerprint> UnsupportedSource() =>
        ManifestOperationResult<SourceFingerprint>.Failure("Unsupported configured source type.");
}
