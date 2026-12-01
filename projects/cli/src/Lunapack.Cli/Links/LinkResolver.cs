using System.IO.Abstractions;
using System.Security.Cryptography;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Links;

internal sealed class LinkResolver(
    IFileSystem fileSystem,
    LinkTargetMapper targetMapper,
    IReadOnlyList<ILinkSourceProvider> sourceProviders,
    ConfiguredSourceIgnoreService? configuredSourceIgnoreService = null
)
{
    private readonly ProjectSourceRegistry<ILinkSourceProvider> _sourceProviderRegistry = new(
        sourceProviders
    );
    private readonly ConfiguredSourceIgnoreService? _sourceIgnoreService =
        configuredSourceIgnoreService;

    public async Task<ManifestOperationResult<LinkResolution>> ResolveAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        string linkName,
        ProjectConfiguration.Link link,
        ConfiguredSourceIdentity? lockedIdentity = null,
        ManagedFileTargetRemapping? targetRemapping = null,
        IReadOnlyDictionary<string, string>? retainedTargets = null,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(link);

        var binding = BindSource(linkName, configuration, link);
        if (binding.Value is not { } boundSource)
        {
            return ManifestOperationResult<LinkResolution>.Failure(
                binding.Error ?? $"Unable to bind link '{linkName}'."
            );
        }

        var (source, provider) = (boundSource.Source, boundSource.Provider);

        var ignoreContext = await LoadSourceIgnoreContextAsync(projectDirectory);
        if (ignoreContext.Value is not { } context)
        {
            return ManifestOperationResult<LinkResolution>.Failure(
                ignoreContext.Error ?? "Unable to load local source ignore settings."
            );
        }

        if (_sourceIgnoreService is not null)
        {
            var ignored = _sourceIgnoreService.IsIgnored(context, source);
            if (!ignored.IsSuccess)
            {
                return ManifestOperationResult<LinkResolution>.Failure(
                    ignored.Error ?? $"Unable to identify source '{source.Name}'."
                );
            }

            if (ignored.Value)
            {
                return ManifestOperationResult<LinkResolution>.Failure(
                    $"Link '{linkName}' requires source '{source.Name}', which is ignored locally. Run 'luna sources unignore {source.Name}' to continue."
                );
            }
        }

        var listingResult = await provider.ListAsync(
            projectDirectory,
            source,
            link,
            lockedIdentity,
            resourceLimits,
            cancellationToken
        );
        if (listingResult.Value is not { } listing)
        {
            return ManifestOperationResult<LinkResolution>.Failure(
                listingResult.Error ?? $"Unable to read link source '{link.Source}'.",
                listingResult.ErrorKind
            );
        }

        using var listingScope = listing;

        return await SelectAndSnapshotAsync(
            projectDirectory,
            linkName,
            link,
            source.Name,
            provider,
            listing,
            lockedIdentity,
            targetRemapping,
            ManagedFileTargetRemapping.FromConfiguration(configuration.Remap),
            retainedTargets,
            resourceLimits ?? ResourceLimits.Default,
            cancellationToken
        );
    }

    private async Task<ManifestOperationResult<LinkResolution>> SelectAndSnapshotAsync(
        string projectDirectory,
        string linkName,
        ProjectConfiguration.Link link,
        string sourceName,
        ILinkSourceProvider provider,
        LinkSourceListing listing,
        ConfiguredSourceIdentity? lockedIdentity,
        ManagedFileTargetRemapping? targetRemapping,
        ManagedFileTargetRemapping configuredRemapping,
        IReadOnlyDictionary<string, string>? retainedTargets,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        if (lockedIdentity is not null && listing.Identity != lockedIdentity)
        {
            return ManifestOperationResult<LinkResolution>.Failure(
                $"Source '{link.Source}' no longer provides the locked identity for link '{linkName}'."
            );
        }

        var selection = LinkSelectionService.Select(linkName, link, listing.Paths, resourceLimits);
        if (selection.Value is not { } selectedPaths)
        {
            return ManifestOperationResult<LinkResolution>.Failure(
                selection.Error ?? $"Unable to select files for link '{linkName}'."
            );
        }

        var mapping = targetMapper.Map(
            projectDirectory,
            linkName,
            link,
            selectedPaths,
            targetRemapping,
            configuredRemapping,
            retainedTargets
        );
        if (mapping.Value is not { } mappings)
        {
            return ManifestOperationResult<LinkResolution>.Failure(
                mapping.Error ?? $"Unable to map targets for link '{linkName}'."
            );
        }

        return await SnapshotAsync(
            provider,
            listing,
            selectedPaths,
            mappings,
            linkName,
            link,
            sourceName,
            resourceLimits,
            cancellationToken
        );
    }

    private ManifestOperationResult<BoundLinkSource> BindSource(
        string linkName,
        ProjectConfiguration configuration,
        ProjectConfiguration.Link link
    )
    {
        var source = configuration.Sources.Find(candidate =>
            string.Equals(candidate.Name, link.Source, StringComparison.Ordinal)
        );
        if (source is null)
        {
            return ManifestOperationResult<BoundLinkSource>.Failure(
                $"Link '{linkName}' references source '{link.Source}' which is not configured."
            );
        }

        if (source is ProjectConfiguration.OciSource)
        {
            return ManifestOperationResult<BoundLinkSource>.Failure(
                $"Link '{linkName}' cannot use OCI source '{source.Name}' because OCI sources provide validated pack releases, not individual files. Use a local or Git source for Luna Links."
            );
        }

        return _sourceProviderRegistry.TryGet(source.Kind, out var provider)
            ? ManifestOperationResult<BoundLinkSource>.Success(
                new BoundLinkSource(source, provider)
            )
            : ManifestOperationResult<BoundLinkSource>.Failure(
                $"Link '{linkName}' references source '{link.Source}' with an unsupported type."
            );
    }

    private Task<
        ManifestOperationResult<ConfiguredSourceIgnoreService.SourceIgnoreContext>
    > LoadSourceIgnoreContextAsync(string projectDirectory) =>
        _sourceIgnoreService is null
            ? Task.FromResult(
                ManifestOperationResult<ConfiguredSourceIgnoreService.SourceIgnoreContext>.Success(
                    ConfiguredSourceIgnoreService.SourceIgnoreContext.Empty
                )
            )
            : _sourceIgnoreService.LoadAsync(projectDirectory);

    private async Task<ManifestOperationResult<LinkResolution>> SnapshotAsync(
        ILinkSourceProvider provider,
        LinkSourceListing listing,
        IReadOnlyList<string> selectedPaths,
        IReadOnlyList<LinkFileMapping> mappings,
        string linkName,
        ProjectConfiguration.Link link,
        string sourceName,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        var workspace = LinkOperationWorkspace.Create(fileSystem);
        try
        {
            var materialization = await provider.MaterializeAsync(
                listing,
                selectedPaths,
                workspace,
                resourceLimits,
                cancellationToken
            );
            if (materialization.Value is not { } snapshotPaths)
            {
                workspace.Dispose();
                return ManifestOperationResult<LinkResolution>.Failure(
                    materialization.Error ?? $"Unable to snapshot link '{linkName}'.",
                    materialization.ErrorKind
                );
            }

            var files = mappings
                .Select(fileMapping => CreateResolvedFile(fileMapping, snapshotPaths))
                .ToList();
            return ManifestOperationResult<LinkResolution>.Success(
                new LinkResolution(
                    workspace,
                    new ResolvedLinkSnapshot(
                        linkName,
                        LinkDefinitionHasher.ComputeSha256(linkName, link),
                        sourceName,
                        listing.Identity,
                        listing.GitSource,
                        files
                    )
                )
            );
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            workspace.Dispose();
            return ManifestOperationResult<LinkResolution>.Failure(
                $"Unable to snapshot link '{linkName}': {exception.Message}"
            );
        }
    }

    private ResolvedLinkFile CreateResolvedFile(
        LinkFileMapping fileMapping,
        IReadOnlyDictionary<string, string> snapshotPaths
    )
    {
        var snapshotPath = snapshotPaths[fileMapping.SourcePath];
        using var snapshot = fileSystem.File.OpenRead(snapshotPath);
        return new ResolvedLinkFile(
            fileMapping.SourcePath,
            fileMapping.DeclaredTargetPath,
            fileMapping.TargetPath,
            Convert.ToHexString(SHA256.HashData(snapshot)),
            snapshotPath
        );
    }
}
