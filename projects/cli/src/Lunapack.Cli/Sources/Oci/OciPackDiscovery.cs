using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using NuGet.Versioning;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciPackDiscovery(
    IFileSystem fileSystem,
    IOciRegistryClient registryClient,
    OciSourceCredentialCoordinator credentialCoordinator,
    OciPackReleaseLoader releaseLoader,
    CliConsole console,
    IOperationSnapshotSecurity? operationSnapshotSecurity = null
)
{
    private readonly OciPackRedirectStore _redirectStore = new(
        registryClient,
        credentialCoordinator,
        console.SourceProgress
    );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        ResourceLimits? resourceLimits = null,
        bool requireComplete = false,
        CancellationToken cancellationToken = default
    ) =>
        BrowseAsync(
            projectDirectory,
            source,
            sourceOrder,
            requestedPacks: null,
            resourceLimits,
            requireComplete: false,
            cancellationToken: cancellationToken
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
        BrowseAsync(
            projectDirectory,
            source,
            sourceOrder,
            requestedPacks,
            resourceLimits,
            requireComplete,
            cancellationToken
        );

    private async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits? resourceLimits,
        bool requireComplete,
        CancellationToken cancellationToken
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var context = CreateContext(projectDirectory, source, effectiveResourceLimits);
        if (context.Value is not { } discoveryContext)
        {
            return Failure<IReadOnlyList<CatalogPack>>(
                context.Error ?? $"OCI source '{source.Name}' is invalid."
            );
        }

        var repositories = await ListRepositoriesAsync(
            projectDirectory,
            source,
            discoveryContext,
            cancellationToken
        );
        if (repositories.Value is not { } repositoryNames)
        {
            return await HandleRepositoryListFailureAsync(
                projectDirectory,
                source,
                sourceOrder,
                requestedPacks,
                effectiveResourceLimits,
                requireComplete,
                repositories,
                cancellationToken
            );
        }

        var result = await DiscoverRepositoriesAsync(
            projectDirectory,
            source,
            sourceOrder,
            discoveryContext,
            repositoryNames,
            cancellationToken
        );
        if (result.HadFailures && result.Packs.Count == 0)
        {
            RestoreFailurePhase(result.FailurePhase);
            return Failure<IReadOnlyList<CatalogPack>>(
                $"OCI source '{source.Name}' could not provide any valid pack releases."
            );
        }

        return CompleteDiscoveryResult(source, requireComplete, result);
    }

    private async Task<List<CatalogPack>> DiscoverRequestedPacksAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?> requestedPacks,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        var packs = new List<CatalogPack>();
        foreach (
            var requestedPack in requestedPacks.OrderBy(pack => pack.Key, StringComparer.Ordinal)
        )
        {
            var result = await ResolveCandidatesAsync(
                projectDirectory,
                source,
                sourceOrder,
                requestedPack.Key,
                requestedPack.Value,
                resourceLimits,
                cancellationToken: cancellationToken
            );
            if (result.Value is { } candidates)
            {
                packs.AddRange(candidates);
                continue;
            }

            console.Warning(
                $"OCI source '{source.Name}' could not query requested pack '{requestedPack.Key}' directly: {result.Error ?? "Unknown registry error."}"
            );
        }

        return packs;
    }

    public static ManifestOperationResult<IReadOnlyList<CatalogPack>> BrowseCached(
        ProjectConfiguration.OciSource source
    )
    {
        return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
            $"OCI source '{source.Name}' was not checked offline; registry metadata is not cached."
        );
    }

    public async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> ResolveCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        string packId,
        string? requestedVersion,
        ResourceLimits? resourceLimits = null,
        bool followRedirects = true,
        CancellationToken cancellationToken = default
    )
    {
        var repository = OciRepositoryTagMapper.CreateRepository(source, packId);
        if (repository.Value is not { } repositoryName)
        {
            return Failure<IReadOnlyList<CatalogPack>>(
                repository.Error ?? $"Pack '{packId}' cannot be represented in this OCI source."
            );
        }

        var context = CreateContext(
            projectDirectory,
            source,
            resourceLimits ?? ResourceLimits.Default
        );
        if (context.Value is not { } discoveryContext)
        {
            return Failure<IReadOnlyList<CatalogPack>>(
                context.Error ?? $"OCI source '{source.Name}' is invalid."
            );
        }

        if (requestedVersion is not null)
        {
            return await ResolveVersionAsync(
                projectDirectory,
                source,
                repositoryName,
                packId,
                requestedVersion,
                sourceOrder,
                discoveryContext,
                followRedirects,
                cancellationToken
            );
        }

        var tags = await ListTagsAsync(
            projectDirectory,
            source,
            repositoryName,
            discoveryContext,
            cancellationToken
        );
        if (tags.Value is not { } repositoryTags)
        {
            return tags.ErrorKind == ManifestOperationErrorKind.PackNotFound
                ? ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success([])
                : Failure<IReadOnlyList<CatalogPack>>(
                    tags.Error ?? $"Unable to list tags for '{repositoryName}'.",
                    tags.ErrorKind
                );
        }

        var result = await DiscoverReleaseTagsAsync(
            projectDirectory,
            source,
            repositoryName,
            packId,
            sourceOrder,
            discoveryContext,
            GetRecentTags(repositoryTags),
            cancellationToken
        );
        return CompletePackResolution(source, packId, result);
    }

    private ManifestOperationResult<IReadOnlyList<CatalogPack>> CompletePackResolution(
        ProjectConfiguration.OciSource source,
        string packId,
        DiscoveryResult result
    )
    {
        if (result.RedirectError is { } redirectError)
        {
            RestoreFailurePhase(result.RedirectFailurePhase);
            return Failure<IReadOnlyList<CatalogPack>>(redirectError);
        }

        if (result.HadFailures && result.Packs.Count == 0)
        {
            RestoreFailurePhase(result.FailurePhase);
            return Failure<IReadOnlyList<CatalogPack>>(
                $"OCI source '{source.Name}' could not provide pack '{packId}'."
            );
        }

        if (result.HadFailures)
        {
            console.Warning(
                $"OCI source '{source.Name}' resolution for '{packId}' is incomplete; some releases were unavailable."
            );
        }

        return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(result.Packs);
    }

    private async Task<
        ManifestOperationResult<IReadOnlyList<CatalogPack>>
    > HandleRepositoryListFailureAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits resourceLimits,
        bool requireComplete,
        ManifestOperationResult<IReadOnlyList<string>> repositories,
        CancellationToken cancellationToken
    )
    {
        if (requestedPacks is not { Count: > 0 })
        {
            return Failure<IReadOnlyList<CatalogPack>>(
                repositories.Error ?? $"Unable to list repositories for '{source.Name}'."
            );
        }

        var directPacks = await DiscoverRequestedPacksAsync(
            projectDirectory,
            source,
            sourceOrder,
            requestedPacks,
            resourceLimits,
            cancellationToken
        );
        var enumerationError = repositories.Error
            ?? $"Unable to enumerate OCI repositories for source '{source.Name}'.";
        console.Warning(
            $"{enumerationError}; catalog enumeration is unavailable; directly queried {requestedPacks.Count} requested pack ID(s), so discovery remains incomplete."
        );
        if (directPacks.Count == 0 || requireComplete)
        {
            console.SourceProgress.SetPhase(SourcePhase.ListOciRepositories, total: null);
            return Failure<IReadOnlyList<CatalogPack>>(
                directPacks.Count == 0
                    ? $"{enumerationError}; no requested OCI releases were found by direct lookup."
                    : $"{enumerationError}; OCI catalog discovery is incomplete."
            );
        }

        return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(directPacks);
    }

    private ManifestOperationResult<IReadOnlyList<CatalogPack>> CompleteDiscoveryResult(
        ProjectConfiguration.OciSource source,
        bool requireComplete,
        DiscoveryResult result
    )
    {
        if (!result.HadFailures)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(result.Packs);
        }

        if (requireComplete)
        {
            RestoreFailurePhase(result.FailurePhase);
            return Failure<IReadOnlyList<CatalogPack>>(
                $"OCI source '{source.Name}' discovery is incomplete; some repositories or releases were unavailable."
            );
        }

        console.Warning(
            $"OCI source '{source.Name}' discovery is incomplete; some repositories or releases were unavailable."
        );
        return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(result.Packs);
    }

    private async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> ResolveVersionAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string repository,
        string packId,
        string requestedVersion,
        int sourceOrder,
        DiscoveryContext context,
        bool followRedirects,
        CancellationToken cancellationToken
    )
    {
        var tag = OciRepositoryTagMapper.CreateTag(requestedVersion);
        if (tag.Value is not { } versionTag)
        {
            return Failure<IReadOnlyList<CatalogPack>>(
                tag.Error ?? $"Version '{requestedVersion}' cannot be represented as an OCI tag."
            );
        }

        if (followRedirects)
        {
            var redirected = await FollowRedirectsAsync(
                projectDirectory,
                source,
                packId,
                versionTag,
                sourceOrder,
                context,
                cancellationToken
            );
            if (!redirected.IsSuccess)
            {
                return Failure<IReadOnlyList<CatalogPack>>(redirected.Error!, redirected.ErrorKind);
            }

            if (redirected.Value is { } renamedPack)
            {
                return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success([renamedPack]);
            }
        }

        var candidate = await LoadCandidateAsync(
            projectDirectory,
            source,
            repository,
            packId,
            versionTag,
            sourceOrder,
            context,
            cancellationToken
        );
        if (candidate.Value is { } pack)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success([pack]);
        }

        if (candidate.ErrorKind == ManifestOperationErrorKind.PackNotFound)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success([]);
        }

        return Failure<IReadOnlyList<CatalogPack>>(
            candidate.Error
                ?? $"OCI reference '{repository}:{versionTag}' is not a LunaPack artifact.",
            candidate.ErrorKind
        );
    }

    private ManifestOperationResult<DiscoveryContext> CreateContext(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        ResourceLimits resourceLimits
    )
    {
        var location = SourceIdentityNormalizer.NormalizeOciLocation(source.Url, source.Path);
        if (!location.IsSuccess)
        {
            return ManifestOperationResult<DiscoveryContext>.Failure(
                location.Error ?? $"OCI source '{source.Name}' is invalid."
            );
        }

        var credentialIdentity = OciSourceCredentialIdentity.Create(
            fileSystem,
            projectDirectory,
            source
        );
        if (credentialIdentity.Value is not { } partitionId)
        {
            return ManifestOperationResult<DiscoveryContext>.Failure(
                credentialIdentity.Error ?? $"OCI source '{source.Name}' is invalid."
            );
        }

        return ManifestOperationResult<DiscoveryContext>.Success(
            new DiscoveryContext(
                new Uri(location.Value.Url),
                partitionId,
                ConfiguredSourceIdentity.Create(source),
                ProjectPath.NormalizeOptional(source.Path)?.Trim('/'),
                resourceLimits
            )
        );
    }

    private async Task<ManifestOperationResult<IReadOnlyList<string>>> ListRepositoriesAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        DiscoveryContext context,
        CancellationToken cancellationToken
    )
    {
        var result = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
                registryClient.ListRepositoriesAsync(
                    context.Registry,
                    credential,
                    context.PartitionId,
                    context.ResourceLimits.FilesPerGraph,
                    CatalogManifestBudget.MaximumManifestBytes,
                    cancellationToken
                ),
            cancellationToken
        );
        return result.Value is { } repositories
            ? ManifestOperationResult<IReadOnlyList<string>>.Success(repositories)
            : ManifestOperationResult<IReadOnlyList<string>>.Failure(
                FormatRegistryFailure(
                    source,
                    result.Failure,
                    "Unable to enumerate OCI repositories."
                )
            );
    }

    private async Task<DiscoveryResult> DiscoverRepositoriesAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        DiscoveryContext context,
        IReadOnlyList<string> repositories,
        CancellationToken cancellationToken
    )
    {
        var packs = new List<CatalogPack>();
        var hadFailures = false;
        SourcePhase? failurePhase = null;
        foreach (var repository in repositories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsUnderConfiguredPath(repository, context.SourcePath))
            {
                continue;
            }

            var result = await DiscoverRepositoryAsync(
                projectDirectory,
                source,
                repository,
                sourceOrder,
                context,
                cancellationToken
            );
            packs.AddRange(result.Packs);
            hadFailures |= result.HadFailures;
            failurePhase ??= result.FailurePhase;
        }

        return new DiscoveryResult(packs, hadFailures, FailurePhase: failurePhase);
    }

    private async Task<DiscoveryResult> DiscoverRepositoryAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string repository,
        int sourceOrder,
        DiscoveryContext context,
        CancellationToken cancellationToken
    )
    {
        var packIdResult = OciRepositoryTagMapper.ReadPackId(repository, source.Path);
        if (packIdResult.Value is not { } packId)
        {
            console.Warning(
                $"Skipping OCI repository '{repository}' from source '{source.Name}': {packIdResult.Error}"
            );
            return new DiscoveryResult([], HadFailures: false);
        }

        var tags = await ListTagsAsync(
            projectDirectory,
            source,
            repository,
            context,
            cancellationToken
        );
        if (tags.Value is not { } repositoryTags)
        {
            if (tags.ErrorKind == ManifestOperationErrorKind.PackNotFound)
            {
                return new DiscoveryResult([], HadFailures: false);
            }

            console.Warning(
                FormatRepositoryFailure(
                    source,
                    repository,
                    tags.Error ?? "Unable to list OCI tags."
                )
            );
            return new DiscoveryResult(
                [],
                HadFailures: true,
                FailurePhase: SourcePhase.ListOciTags
            );
        }

        return await DiscoverReleaseTagsAsync(
            projectDirectory,
            source,
            repository,
            packId,
            sourceOrder,
            context,
            GetRecentTags(repositoryTags),
            cancellationToken
        );
    }

    private async Task<DiscoveryResult> DiscoverReleaseTagsAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string repository,
        string packId,
        int sourceOrder,
        DiscoveryContext context,
        IReadOnlyList<ReleaseTag> releaseTags,
        CancellationToken cancellationToken
    )
    {
        var packs = new List<CatalogPack>();
        var hadFailures = false;
        string? redirectError = null;
        SourcePhase? failurePhase = null;
        SourcePhase? redirectFailurePhase = null;
        for (var index = 0; index < releaseTags.Count; index++)
        {
            console.SourceProgress.SetPhase(SourcePhase.ReadOciManifest, releaseTags.Count, index);
            var releaseTag = releaseTags[index];
            cancellationToken.ThrowIfCancellationRequested();
            if (releaseTag.IsRedirected)
            {
                var redirected = await LoadListedRedirectAsync(
                    projectDirectory,
                    source,
                    packId,
                    releaseTag.Tag,
                    sourceOrder,
                    context,
                    cancellationToken
                );
                if (redirected.Value is { } renamedPack)
                {
                    packs.Add(renamedPack);
                    continue;
                }

                hadFailures = true;
                redirectError ??= redirected.Error;
                redirectFailurePhase ??= console.SourceProgress.CurrentPhase;
                failurePhase ??= console.SourceProgress.CurrentPhase;
                console.Warning(redirected.Error!);
                continue;
            }

            var candidate = await LoadCandidateAsync(
                projectDirectory,
                source,
                repository,
                packId,
                releaseTag.Tag,
                sourceOrder,
                context,
                cancellationToken
            );
            if (candidate.Value is { } pack)
            {
                packs.Add(pack);
            }
            else if (!candidate.IsSuccess)
            {
                if (candidate.ErrorKind == ManifestOperationErrorKind.PackNotFound)
                {
                    continue;
                }

                hadFailures = true;
                failurePhase ??= console.SourceProgress.CurrentPhase;
                console.Warning(
                    FormatRepositoryFailure(
                        source,
                        repository,
                        candidate.Error ?? $"Unable to read tag '{releaseTag.Tag}'."
                    )
                );
            }
        }

        return new DiscoveryResult(
            packs,
            hadFailures,
            redirectError,
            failurePhase,
            redirectFailurePhase
        );
    }

    private async Task<ManifestOperationResult<CatalogPack>> LoadListedRedirectAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string packId,
        string versionTag,
        int sourceOrder,
        DiscoveryContext context,
        CancellationToken cancellationToken
    )
    {
        var redirected = await FollowRedirectsAsync(
            projectDirectory,
            source,
            packId,
            versionTag,
            sourceOrder,
            context,
            cancellationToken
        );

        // The registry listed a redirect, so never offer the earlier release instead.
        return redirected.Value is { } pack
            ? ManifestOperationResult<CatalogPack>.Success(pack)
            : ManifestOperationResult<CatalogPack>.Failure(
                redirected.Error
                    ?? $"OCI source '{source.Name}' listed a redirect for '{packId}' at '{versionTag}', but did not return it."
            );
    }

    /// <summary>
    /// Returns the current pack of a renamed release, or null when the release has no redirect.
    /// The redirect in the earlier repository and the <c>replaces</c> list of the new pack must
    /// agree, so neither repository can redirect consumers alone.
    /// </summary>
    private async Task<ManifestOperationResult<CatalogPack?>> FollowRedirectsAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string packId,
        string versionTag,
        int sourceOrder,
        DiscoveryContext context,
        CancellationToken cancellationToken
    )
    {
        var location = new OciPackRedirectStore.Location(context.Registry, context.PartitionId);
        var visited = new HashSet<string>(StringComparer.Ordinal) { packId };
        var unconfirmed = new HashSet<string>(StringComparer.Ordinal);
        var currentId = packId;
        CatalogPack? current = null;
        while (true)
        {
            var lookup = await _redirectStore.ReadAsync(
                projectDirectory,
                source,
                location,
                currentId,
                versionTag,
                cancellationToken
            );
            if (lookup.Value is not { } redirect)
            {
                return ManifestOperationResult<CatalogPack?>.Failure(lookup.Error!);
            }

            if (redirect.ReplacedBy is not { } replacedBy)
            {
                break;
            }

            if (
                !visited.Add(replacedBy)
                || visited.Count > PackRedirectIndex.MaximumChainLength + 1
            )
            {
                return ManifestOperationResult<CatalogPack?>.Failure(
                    $"OCI source '{source.Name}' pack redirect for '{packId}' at '{versionTag}' contains a cycle or exceeds its {PackRedirectIndex.MaximumChainLength} step limit."
                );
            }

            unconfirmed.Add(currentId);
            var target = await LoadRedirectTargetAsync(
                projectDirectory,
                source,
                replacedBy,
                versionTag,
                sourceOrder,
                context,
                cancellationToken
            );
            if (!target.IsSuccess)
            {
                return target;
            }

            // An intermediate pack may be gone, as long as a later pack confirms its earlier IDs.
            current = target.Value;
            if (current is not null)
            {
                unconfirmed.ExceptWith(current.Manifest.Replaces ?? []);
                if (unconfirmed.Count > 0)
                {
                    return ManifestOperationResult<CatalogPack?>.Failure(
                        $"OCI source '{source.Name}' redirects '{unconfirmed.First()}' to '{replacedBy}' at '{versionTag}', but '{replacedBy}' does not list it in 'replaces'."
                    );
                }
            }

            currentId = replacedBy;
        }

        if (visited.Count == 1)
        {
            return ManifestOperationResult<CatalogPack?>.Success(null);
        }

        return CompleteRedirect(source, packId, currentId, versionTag, current);
    }

    private static ManifestOperationResult<CatalogPack?> CompleteRedirect(
        ProjectConfiguration.OciSource source,
        string packId,
        string currentId,
        string versionTag,
        CatalogPack? current
    ) =>
        current is null
            ? ManifestOperationResult<CatalogPack?>.Failure(
                $"OCI source '{source.Name}' redirects '{packId}' to '{currentId}' at '{versionTag}', but that release does not exist."
            )
            : ManifestOperationResult<CatalogPack?>.Success(
                current with
                {
                    ConfirmedReplaces = [packId],
                }
            );

    private async Task<ManifestOperationResult<CatalogPack?>> LoadRedirectTargetAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string packId,
        string versionTag,
        int sourceOrder,
        DiscoveryContext context,
        CancellationToken cancellationToken
    )
    {
        var repository = OciRepositoryTagMapper.CreateRepository(source, packId);
        if (repository.Value is not { } repositoryName)
        {
            return ManifestOperationResult<CatalogPack?>.Failure(repository.Error!);
        }

        var candidate = await LoadCandidateAsync(
            projectDirectory,
            source,
            repositoryName,
            packId,
            versionTag,
            sourceOrder,
            context,
            cancellationToken
        );
        return candidate.ErrorKind == ManifestOperationErrorKind.PackNotFound
            ? ManifestOperationResult<CatalogPack?>.Success(null)
            : candidate;
    }

    /// <summary>Returns the renamed releases among the requested installed packs.</summary>
    public async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseRedirectsAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        int sourceOrder,
        IReadOnlyList<PackRedirectRequest> requests,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken = default
    )
    {
        var context = CreateContext(projectDirectory, source, resourceLimits);
        if (context.Value is not { } discoveryContext)
        {
            return Failure<IReadOnlyList<CatalogPack>>(context.Error!);
        }

        var packs = new List<CatalogPack>();
        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (OciRepositoryTagMapper.CreateTag(request.Version).Value is not { } versionTag)
            {
                continue;
            }

            var redirected = await FollowRedirectsAsync(
                projectDirectory,
                source,
                request.Id,
                versionTag,
                sourceOrder,
                discoveryContext,
                cancellationToken
            );
            if (!redirected.IsSuccess)
            {
                return Failure<IReadOnlyList<CatalogPack>>(redirected.Error!, redirected.ErrorKind);
            }

            if (redirected.Value is not { } renamedPack)
            {
                continue;
            }

            packs.Add(renamedPack);
            if (!request.IsFloating)
            {
                continue;
            }

            var releases = await ResolveCandidatesAsync(
                projectDirectory,
                source,
                sourceOrder,
                request.Id,
                requestedVersion: null,
                resourceLimits,
                cancellationToken: cancellationToken
            );
            if (releases.Value is not { } candidates)
            {
                return releases;
            }

            packs.AddRange(candidates);
        }

        return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(packs);
    }

    private async Task<ManifestOperationResult<IReadOnlyList<string>>> ListTagsAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string repository,
        DiscoveryContext context,
        CancellationToken cancellationToken
    )
    {
        console.SourceProgress.SetPhase(SourcePhase.ListOciTags, total: null);
        var result = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
                registryClient.ListTagsAsync(
                    context.Registry,
                    repository,
                    credential,
                    context.PartitionId,
                    context.ResourceLimits.FilesPerGraph,
                    CatalogManifestBudget.MaximumManifestBytes,
                    cancellationToken
                ),
            cancellationToken
        );
        return result.Value is { } tags
            ? ManifestOperationResult<IReadOnlyList<string>>.Success(tags)
            : ManifestOperationResult<IReadOnlyList<string>>.Failure(
                result.Failure?.Message ?? "Unable to list OCI tags.",
                result.Failure?.Kind == OciRegistryFailureKind.NotFound
                    ? ManifestOperationErrorKind.PackNotFound
                    : ManifestOperationErrorKind.General
            );
    }

    private async Task<ManifestOperationResult<CatalogPack?>> LoadCandidateAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string repository,
        string packId,
        string tag,
        int sourceOrder,
        DiscoveryContext context,
        CancellationToken cancellationToken
    )
    {
        var temporaryWorkspace = OciTemporaryWorkspace.Create(
            fileSystem,
            operationSnapshotSecurity
        );
        if (temporaryWorkspace.Value is not { } workspace)
        {
            return ManifestOperationResult<CatalogPack?>.Failure(
                temporaryWorkspace.Error ?? "Unable to create an OCI workspace."
            );
        }

        using (workspace)
        {
            var release = await releaseLoader.FetchAsync(
                projectDirectory,
                source,
                repository,
                packId,
                tag,
                workspace.Path,
                cancellationToken: cancellationToken
            );
            if (release.Value is not { } packRelease)
            {
                return release.IsSuccess
                    ? ManifestOperationResult<CatalogPack?>.Success(null)
                    : ManifestOperationResult<CatalogPack?>.Failure(
                        release.Error ?? $"Unable to read OCI release '{repository}:{tag}'.",
                        release.ErrorKind
                    );
            }

            return ManifestOperationResult<CatalogPack?>.Success(
                new CatalogPack(
                    string.Empty,
                    string.Empty,
                    sourceOrder,
                    packRelease.Manifest,
                    packRelease.Version,
                    source.Name,
                    context.SourceIdentity,
                    RepositoryPath: repository,
                    OciSource: packRelease.Provenance
                )
            );
        }
    }

    private static IReadOnlyList<ReleaseTag> GetRecentTags(IReadOnlyList<string> tags)
    {
        var redirectedTags = tags.Select(OciPackRedirectArtifact.ReadVersionTag)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var versions = new List<ReleaseTag>();
        var seenTags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tag in tags.Concat(redirectedTags))
        {
            if (!seenTags.Add(tag))
            {
                continue;
            }

            var versionResult = OciRepositoryTagMapper.ReadVersion(tag);
            if (
                versionResult.Value is { } version
                && NuGetVersion.TryParse(version, out var parsedVersion)
            )
            {
                versions.Add(new ReleaseTag(tag, parsedVersion, redirectedTags.Contains(tag)));
            }
        }

        return
        [
            .. versions
                .OrderByDescending(release => release.Version, VersionComparer.VersionRelease)
                .ThenBy(release => release.Tag, StringComparer.Ordinal)
                .Take(PackCatalog.MaximumVersionCount),
        ];
    }

    private static bool IsUnderConfiguredPath(string repository, string? sourcePath) =>
        sourcePath is null || repository.StartsWith($"{sourcePath}/", StringComparison.Ordinal);

    private static string FormatRegistryFailure(
        ProjectConfiguration.OciSource source,
        OciRegistryFailure? failure,
        string fallback
    ) => $"OCI source '{source.Name}': {failure?.Message ?? fallback}";

    private static string FormatRepositoryFailure(
        ProjectConfiguration.OciSource source,
        string repository,
        string error
    ) => $"OCI source '{source.Name}' repository '{repository}': {error}";

    private static ManifestOperationResult<T> Failure<T>(
        string message,
        ManifestOperationErrorKind errorKind = ManifestOperationErrorKind.General
    ) => ManifestOperationResult<T>.Failure(message, errorKind);

    private void RestoreFailurePhase(SourcePhase? phase)
    {
        if (phase is { } failurePhase)
        {
            console.SourceProgress.SetPhase(failurePhase, total: null);
        }
    }

    private sealed record DiscoveryContext(
        Uri Registry,
        string PartitionId,
        ConfiguredSourceIdentity SourceIdentity,
        string? SourcePath,
        ResourceLimits ResourceLimits
    );

    private sealed record DiscoveryResult(
        List<CatalogPack> Packs,
        bool HadFailures,
        string? RedirectError = null,
        SourcePhase? FailurePhase = null,
        SourcePhase? RedirectFailurePhase = null
    );

    private sealed record ReleaseTag(string Tag, NuGetVersion Version, bool IsRedirected);
}
