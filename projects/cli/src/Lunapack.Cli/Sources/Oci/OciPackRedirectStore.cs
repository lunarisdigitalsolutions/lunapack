using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources.Oci;

/// <summary>Reads and writes pack redirects in an OCI registry.</summary>
internal sealed class OciPackRedirectStore(
    IOciRegistryClient registryClient,
    OciSourceCredentialCoordinator credentialCoordinator,
    SourceProgressReporter? sourceProgress = null
)
{
    internal sealed record Location(Uri Registry, string PartitionId);

    internal sealed record Lookup(string? ReplacedBy);

    /// <summary>
    /// Reads the redirect of one release. Only a missing redirect tag means "not renamed"; every
    /// other problem is an error, so a caller cannot silently use the earlier pack.
    /// </summary>
    public async Task<ManifestOperationResult<Lookup>> ReadAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        Location location,
        string packId,
        string versionTag,
        CancellationToken cancellationToken
    )
    {
        var repository = OciRepositoryTagMapper.CreateRepository(source, packId);
        if (repository.Value is not { } repositoryName)
        {
            return Failure<Lookup>(repository.Error!);
        }

        var tag = OciPackRedirectArtifact.CreateTag(versionTag);
        if (tag.Value is not { } redirectTag)
        {
            // A release whose redirect tag does not fit cannot have a redirect.
            return ManifestOperationResult<Lookup>.Success(new Lookup(null));
        }

        var fetched = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
                FetchManifestAsync(
                    location,
                    repositoryName,
                    redirectTag,
                    credential,
                    cancellationToken
                ),
            cancellationToken
        );
        if (fetched.Value is not { } manifest)
        {
            return fetched.Failure?.Kind == OciRegistryFailureKind.NotFound
                ? ManifestOperationResult<Lookup>.Success(new Lookup(null))
                : Failure<Lookup>(
                    FormatError(source, repositoryName, redirectTag, fetched.Failure?.Message)
                );
        }

        var config = OciPackRedirectArtifact.ReadManifest(manifest);
        if (config.Value is not { } descriptor)
        {
            return Failure<Lookup>(FormatError(source, repositoryName, redirectTag, config.Error));
        }

        using var buffer = new MemoryStream();
        var transfer = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
            {
                sourceProgress?.SetPhase(SourcePhase.DownloadOciContent, total: null);
                buffer.SetLength(0);
                return registryClient.FetchBlobAsync(
                    location.Registry,
                    repositoryName,
                    descriptor,
                    buffer,
                    OciPackRedirectArtifact.MaximumMetadataBytes,
                    credential,
                    location.PartitionId,
                    cancellationToken
                );
            },
            cancellationToken
        );
        if (transfer.Failure is { } transferFailure)
        {
            return Failure<Lookup>(
                FormatError(source, repositoryName, redirectTag, transferFailure.Message)
            );
        }

        var replacement = OciPackRedirectArtifact.ReadReplacement(
            buffer.ToArray(),
            descriptor,
            packId,
            versionTag
        );
        return replacement.Value is { } replacedBy
            ? ManifestOperationResult<Lookup>.Success(new Lookup(replacedBy))
            : Failure<Lookup>(FormatError(source, repositoryName, redirectTag, replacement.Error));
    }

    private Task<OciRegistryResult<OciRegistryManifest>> FetchManifestAsync(
        Location location,
        string repository,
        string tag,
        OciRegistryCredential? credential,
        CancellationToken cancellationToken
    )
    {
        sourceProgress?.SetPhase(SourcePhase.ReadOciManifest, total: null);
        return registryClient.FetchManifestAsync(
            location.Registry,
            repository,
            tag,
            credential,
            location.PartitionId,
            cancellationToken
        );
    }

    /// <summary>
    /// Checks write access to the repository of an earlier ID by uploading the redirect content
    /// without its tag. The content has no effect until <see cref="PublishAsync"/> adds the tag.
    /// </summary>
    public async Task<ManifestOperationResult<bool>> PrepareAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        Location location,
        string packId,
        string replacedBy,
        string version,
        CancellationToken cancellationToken
    )
    {
        var repository = OciRepositoryTagMapper.CreateRepository(source, packId);
        if (repository.Value is not { } repositoryName)
        {
            return Failure<bool>(repository.Error!);
        }

        var pushFailure = await PushAsync(
            projectDirectory,
            source,
            location,
            repositoryName,
            tag: null,
            OciPackRedirectArtifact.Create(packId, replacedBy, version),
            cancellationToken
        );
        return pushFailure is null
            ? ManifestOperationResult<bool>.Success(true)
            : Failure<bool>(
                $"OCI source '{source.Name}' repository '{repositoryName}': Unable to add a pack redirect. {pushFailure.Message}"
            );
    }

    /// <summary>Publishes one redirect and reads it back.</summary>
    public async Task<ManifestOperationResult<bool>> PublishAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        Location location,
        string packId,
        string replacedBy,
        string version,
        CancellationToken cancellationToken
    )
    {
        var repository = OciRepositoryTagMapper.CreateRepository(source, packId);
        var versionTag = OciRepositoryTagMapper.CreateTag(version);
        if (repository.Value is not { } repositoryName || versionTag.Value is not { } tag)
        {
            return Failure<bool>((repository.Error ?? versionTag.Error)!);
        }

        var redirectTag = OciPackRedirectArtifact.CreateTag(tag);
        if (redirectTag.Value is not { } redirectTagName)
        {
            return Failure<bool>(redirectTag.Error!);
        }

        var existing = await FindExistingAsync(
            projectDirectory,
            source,
            location,
            packId,
            replacedBy,
            tag,
            cancellationToken
        );
        if (!existing.IsSuccess || existing.Value)
        {
            return existing;
        }

        var pushFailure = await PushAsync(
            projectDirectory,
            source,
            location,
            repositoryName,
            redirectTagName,
            OciPackRedirectArtifact.Create(packId, replacedBy, version),
            cancellationToken
        );
        if (pushFailure is not null)
        {
            return Failure<bool>(
                FormatError(source, repositoryName, redirectTagName, pushFailure.Message)
            );
        }

        var published = await ReadAsync(
            projectDirectory,
            source,
            location,
            packId,
            tag,
            cancellationToken
        );
        if (published.Value is not { } lookup)
        {
            return Failure<bool>(published.Error!);
        }

        return string.Equals(lookup.ReplacedBy, replacedBy, StringComparison.Ordinal)
            ? ManifestOperationResult<bool>.Success(true)
            : Failure<bool>(
                FormatError(
                    source,
                    repositoryName,
                    redirectTagName,
                    "The registry returned a different redirect after publishing."
                )
            );
    }

    /// <summary>
    /// Checks again whether the release already has a redirect. Registries have no create-only push
    /// for tags, so this catches a redirect that appeared since planning. Only immutable tags in the
    /// registry exclude the remaining race.
    /// </summary>
    private async Task<ManifestOperationResult<bool>> FindExistingAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        Location location,
        string packId,
        string replacedBy,
        string versionTag,
        CancellationToken cancellationToken
    )
    {
        var current = await ReadAsync(
            projectDirectory,
            source,
            location,
            packId,
            versionTag,
            cancellationToken
        );
        if (current.Value is not { } redirect)
        {
            return Failure<bool>(current.Error!);
        }

        return
            redirect.ReplacedBy is null
            || string.Equals(redirect.ReplacedBy, replacedBy, StringComparison.Ordinal)
            ? ManifestOperationResult<bool>.Success(redirect.ReplacedBy is not null)
            : Failure<bool>(
                $"OCI source '{source.Name}': '{packId}:{versionTag}' already redirects to '{redirect.ReplacedBy}'."
            );
    }

    /// <param name="tag">The redirect tag, or null to upload only the content.</param>
    private async Task<OciRegistryFailure?> PushAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        Location location,
        string repository,
        string? tag,
        OciPackRedirectArtifact.PreparedRedirect redirect,
        CancellationToken cancellationToken
    )
    {
        var contentFailure = await PushContentAsync(redirect.ConfigContent, (stream, credential) =>
            PushBlob(redirect.ConfigDescriptor, stream, credential)
        )
            ?? await PushContentAsync(redirect.LayerContent, (stream, credential) =>
                PushBlob(redirect.LayerDescriptor, stream, credential)
            );
        return contentFailure is not null || tag is null
            ? contentFailure
            : await PushContentAsync(redirect.ManifestContent, (stream, credential) =>
                registryClient.PushManifestAsync(
                    location.Registry,
                    repository,
                    redirect.ManifestDescriptor,
                    stream,
                    tag,
                    credential,
                    location.PartitionId,
                    cancellationToken
                )
            );

        Task<OciRegistryResult<OciRegistryUnit>> PushBlob(
            OciRegistryDescriptor descriptor,
            Stream stream,
            OciRegistryCredential? credential
        ) =>
            registryClient.PushBlobAsync(
                location.Registry,
                repository,
                descriptor,
                stream,
                credential,
                location.PartitionId,
                cancellationToken
            );

        async Task<OciRegistryFailure?> PushContentAsync(
            byte[] content,
            Func<Stream, OciRegistryCredential?, Task<OciRegistryResult<OciRegistryUnit>>> push
        )
        {
            await using var stream = new MemoryStream(content, writable: false);
            var pushed = await credentialCoordinator.ExecuteAsync(
                projectDirectory,
                source,
                credential =>
                {
                    stream.Position = 0;
                    return push(stream, credential);
                },
                cancellationToken
            );
            return pushed.Failure;
        }
    }

    private static string FormatError(
        ProjectConfiguration.OciSource source,
        string repository,
        string tag,
        string? error
    ) =>
        $"OCI source '{source.Name}' pack redirect '{repository}:{tag}': {error ?? "The registry operation failed."}";

    private static ManifestOperationResult<T> Failure<T>(string error) =>
        ManifestOperationResult<T>.Failure(error);
}
