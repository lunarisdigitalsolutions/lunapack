using System.IO.Abstractions;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Doctor;

internal sealed class DoctorRemoteSourceProbe : IDoctorRemoteSourceProbe
{
    private readonly GitDoctorRemoteSourceProvider _git;
    private readonly OciDoctorRemoteSourceProvider _oci;
    private readonly ProjectSourceRegistry<IDoctorRemoteSourceProvider> _providers;

    public DoctorRemoteSourceProbe(
        IFileSystem fileSystem,
        IGitProcessRunner gitProcessRunner,
        IOciRegistryAvailabilityClient ociRegistryClient,
        ISourceCredentialStore credentialStore,
        bool? canReadStoredCredentials = null
    )
    {
        _git = new GitDoctorRemoteSourceProvider(gitProcessRunner);
        _oci = new OciDoctorRemoteSourceProvider(
            fileSystem,
            ociRegistryClient,
            credentialStore,
            canReadStoredCredentials
        );
        _providers = new([_git, _oci]);
    }

    public bool CanProbe(ProjectConfiguration.Source source) =>
        source.Kind is ProjectSourceKind.Git or ProjectSourceKind.Oci;

    public Task<DoctorRemoteProbeResult> ProbeAsync(
        string projectDirectory,
        ProjectState projectState,
        ProjectConfiguration.Source source,
        CancellationToken cancellationToken
    ) =>
        _providers
            .Get(source)
            .ProbeAsync(projectDirectory, projectState, source, cancellationToken);

    internal Task<DoctorRemoteProbeResult> ProbeGitAsync(
        ProjectConfiguration.GitSource source,
        CancellationToken cancellationToken
    ) => _git.ProbeAsync(source, cancellationToken);

    internal Task<DoctorRemoteProbeResult> ProbeOciAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string? packId,
        CancellationToken cancellationToken
    ) => _oci.ProbeAsync(projectDirectory, source, packId, cancellationToken);
}
