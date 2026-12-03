using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitProjectSourceIdentityProvider : IProjectSourceIdentityProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Git;

    public ManifestOperationResult<SourceFingerprint> CreateFingerprint(
        ProjectConfiguration.Source source
    ) =>
        source is ProjectConfiguration.GitSource git
            ? SourceIdentityNormalizer.CreateGit(git.Url, git.Ref, git.Path)
            : UnsupportedSource();

    public ManifestOperationResult<SourceFingerprint> CreateFingerprint(
        ConfiguredSourceIdentity identity
    ) =>
        SourceIdentityNormalizer.CreateGit(
            identity.Url ?? string.Empty,
            identity.Ref,
            identity.Path
        );

    public ConfiguredSourceIdentity CreateIdentity(ProjectConfiguration.Source source)
    {
        var git = RequireGit(source);
        return ConfiguredSourceIdentity.CreateGit(git.Url, git.Ref, git.Path);
    }

    public string FormatFingerprint(SourceFingerprint fingerprint) =>
        $"{fingerprint.Type}:{fingerprint.Identity}@{fingerprint.Ref}#{fingerprint.Path}";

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

    public ProjectConfiguration.Source Normalize(ProjectConfiguration.Source source) =>
        RequireGit(source) with
        {
            Path = ProjectPath.NormalizeOptional(RequireGit(source).Path),
        };

    public ManifestOperationResult<ConfiguredSourceIdentity> ResolveIdentityForTrust(
        IFileSystem fileSystem,
        string projectDirectory,
        ConfiguredSourceIdentity identity
    ) => ManifestOperationResult<ConfiguredSourceIdentity>.Success(identity);

    private static ProjectConfiguration.GitSource RequireGit(ProjectConfiguration.Source source) =>
        source as ProjectConfiguration.GitSource
        ?? throw new ArgumentException("A Git source is required.", nameof(source));

    private static ManifestOperationResult<SourceFingerprint> UnsupportedSource() =>
        ManifestOperationResult<SourceFingerprint>.Failure("Unsupported configured source type.");
}
