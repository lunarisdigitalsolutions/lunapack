using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal interface IProjectSourceIdentityProvider : IProjectSourceCapability
{
    ManifestOperationResult<SourceFingerprint> CreateFingerprint(
        ProjectConfiguration.Source source
    );

    ManifestOperationResult<SourceFingerprint> CreateFingerprint(ConfiguredSourceIdentity identity);

    ConfiguredSourceIdentity CreateIdentity(ProjectConfiguration.Source source);

    string FormatFingerprint(SourceFingerprint fingerprint);

    ManifestOperationResult<ConfiguredSourceIdentity> CreateIdentityForIgnore(
        IFileSystem fileSystem,
        string canonicalProjectDirectory,
        ProjectConfiguration.Source source
    );

    ManifestOperationResult<ConfiguredSourceIdentity> CreateIdentityForTrust(
        IFileSystem fileSystem,
        string projectDirectory,
        ProjectConfiguration.Source source
    );

    ProjectConfiguration.Source Normalize(ProjectConfiguration.Source source);

    ManifestOperationResult<ConfiguredSourceIdentity> ResolveIdentityForTrust(
        IFileSystem fileSystem,
        string projectDirectory,
        ConfiguredSourceIdentity identity
    );
}
