using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Cache.PackContent;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Packs.Publishing;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Oci.NativeCredentials;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciPackSource : IDisposable
{
    private readonly OciSourceCredentialCoordinator _credentialCoordinator;
    private readonly OciPackDiscovery _discovery;
    private readonly IOciRegistryClient _registryClient;
    private readonly OciPackReleaseLoader _releaseLoader;
    private readonly SourceProgressReporter _progress;

    public OciPackSource(
        IFileSystem fileSystem,
        CliConsole console,
        IOciRegistryClient? registryClient = null,
        ISourceCredentialStore? credentialStore = null,
        IOciCredentialPrompt? credentialPrompt = null,
        IOciAccessTokenProvider? accessTokenProvider = null,
        IOperationSnapshotSecurity? operationSnapshotSecurity = null,
        PackContentCache? packContentCache = null
    )
    {
        _progress = console.SourceProgress;
        _registryClient = registryClient
            ?? new OciDistributionRegistryClient(accessTokenProvider: accessTokenProvider);
        _credentialCoordinator = new OciSourceCredentialCoordinator(
            fileSystem,
            credentialStore ?? new NativeSourceCredentialStore(),
            credentialPrompt ?? new ConsoleOciCredentialPrompt(console),
            console
        );
        _releaseLoader = new OciPackReleaseLoader(
            fileSystem,
            _registryClient,
            _credentialCoordinator,
            new PackManifestStore(fileSystem),
            packContentCache ?? new PackContentCache(fileSystem),
            _progress
        );
        _discovery = new OciPackDiscovery(
            fileSystem,
            _registryClient,
            _credentialCoordinator,
            _releaseLoader,
            console,
            operationSnapshotSecurity
        );
    }

    public IPackPublisher CreatePublisher(
        IFileSystem fileSystem,
        PackManifestStore packManifestStore,
        PackAuthoringValidationService authoringValidationService,
        IGitProcessRunner gitProcessRunner
    ) =>
        new OciPackPublisher(
            fileSystem,
            _registryClient,
            _credentialCoordinator,
            packManifestStore,
            authoringValidationService,
            gitProcessRunner,
            sourceProgress: _progress
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    ) =>
        _progress.TrackAsync(
            source.Name,
            SourcePhase.ListOciRepositories,
            () =>
                _discovery.BrowseAsync(
                    projectDirectory,
                    source,
                    sourceOrder,
                    resourceLimits,
                    requireComplete: false,
                    cancellationToken
                ),
            cancellationToken
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseForUpdatesAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?> requestedPacks,
        ResourceLimits? resourceLimits = null,
        bool requireComplete = false,
        CancellationToken cancellationToken = default
    ) =>
        _progress.TrackAsync(
            source.Name,
            SourcePhase.ListOciRepositories,
            () =>
                _discovery.BrowseForUpdatesAsync(
                    projectDirectory,
                    source,
                    sourceOrder,
                    requestedPacks,
                    resourceLimits,
                    requireComplete,
                    cancellationToken
                ),
            cancellationToken
        );

    public static ManifestOperationResult<IReadOnlyList<CatalogPack>> BrowseCached(
        ProjectConfiguration.OciSource source
    ) => OciPackDiscovery.BrowseCached(source);

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> ResolveCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        string packId,
        string? requestedVersion,
        ResourceLimits? resourceLimits = null,
        bool followRedirects = true,
        CancellationToken cancellationToken = default
    ) =>
        _progress.TrackAsync(
            source.Name,
            SourcePhase.ReadOciManifest,
            () =>
                _discovery.ResolveCandidatesAsync(
                    projectDirectory,
                    source,
                    sourceOrder,
                    packId,
                    requestedVersion,
                    resourceLimits,
                    followRedirects,
                    cancellationToken
                ),
            cancellationToken
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseRedirectsAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        IReadOnlyList<PackRedirectRequest> requests,
        ResourceLimits resourceLimits
    ) =>
        _progress.TrackAsync(source.Name, SourcePhase.ReadOciManifest, () =>
            _discovery.BrowseRedirectsAsync(
                projectDirectory,
                source,
                sourceOrder,
                requests,
                resourceLimits
            )
        );

    public Task<ManifestOperationResult<OciPackRelease?>> FetchReleaseAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string repository,
        string repositoryPackId,
        string tag,
        string workspace,
        string? expectedManifestDigest = null,
        string? expectedContentDigest = null,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    ) =>
        _progress.TrackAsync(
            source.Name,
            SourcePhase.ReadOciManifest,
            () =>
                _releaseLoader.FetchAsync(
                    projectDirectory,
                    source,
                    repository,
                    repositoryPackId,
                    tag,
                    workspace,
                    expectedManifestDigest,
                    expectedContentDigest,
                    resourceLimits,
                    cancellationToken
                ),
            cancellationToken
        );

    public void Dispose() => _credentialCoordinator.Dispose();
}
