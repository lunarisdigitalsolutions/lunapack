using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Packs.Publishing;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciPackPublisher(
    IFileSystem fileSystem,
    IOciRegistryClient registryClient,
    OciSourceCredentialCoordinator credentialCoordinator,
    PackManifestStore packManifestStore,
    PackAuthoringValidationService authoringValidationService,
    IGitProcessRunner gitProcessRunner,
    IOperationSnapshotSecurity? snapshotSecurity = null,
    SourceProgressReporter? sourceProgress = null
) : IPackPublisher
{
    private static readonly TimeSpan _sourceMetadataTimeout = TimeSpan.FromSeconds(5);
    private readonly SourceProgressReporter _progress = sourceProgress
        ?? SourceProgressReporter.Disabled;

    private readonly OciPackRedirectPublisher _redirectPublisher = new(
        registryClient,
        credentialCoordinator
    );

    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public Task<ManifestOperationResult<PackPublicationResult>> PublishAsync(
        string projectDirectory,
        string packDirectory,
        ProjectConfiguration.Source source,
        bool allowHiddenCharacters,
        CancellationToken cancellationToken = default
    ) =>
        PublishAsync(
            projectDirectory,
            packDirectory,
            source,
            null,
            allowHiddenCharacters,
            cancellationToken
        );

    public Task<ManifestOperationResult<PackPublicationResult>> PublishAsync(
        string projectDirectory,
        string packDirectory,
        ProjectConfiguration.Source source,
        CancellationToken cancellationToken
    ) => PublishAsync(projectDirectory, packDirectory, source, null, false, cancellationToken);

    public Task<ManifestOperationResult<PackPublicationResult>> PublishAsync(
        string projectDirectory,
        string packDirectory,
        ProjectConfiguration.Source source,
        ResourceLimits? resourceLimits,
        CancellationToken cancellationToken
    ) =>
        PublishAsync(
            projectDirectory,
            packDirectory,
            source,
            resourceLimits,
            false,
            cancellationToken
        );

    public Task<ManifestOperationResult<PackPublicationResult>> PublishAsync(
        string projectDirectory,
        string packDirectory,
        ProjectConfiguration.Source source,
        ResourceLimits? resourceLimits,
        bool allowHiddenCharacters = false,
        CancellationToken cancellationToken = default
    ) =>
        _progress.TrackAsync(
            source.Name,
            SourcePhase.PrepareOciPublication,
            () =>
                PublishCoreAsync(
                    projectDirectory,
                    packDirectory,
                    source,
                    resourceLimits,
                    allowHiddenCharacters,
                    cancellationToken
                ),
            cancellationToken
        );

    private async Task<ManifestOperationResult<PackPublicationResult>> PublishCoreAsync(
        string projectDirectory,
        string packDirectory,
        ProjectConfiguration.Source source,
        ResourceLimits? resourceLimits,
        bool allowHiddenCharacters,
        CancellationToken cancellationToken
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        if (source is not ProjectConfiguration.OciSource ociSource)
        {
            return Failure<PackPublicationResult>(
                $"Pack source '{source.Name}' does not support OCI publishing."
            );
        }

        var workspaceResult = OciTemporaryWorkspace.Create(fileSystem, snapshotSecurity);
        if (workspaceResult.Value is not { } workspace)
        {
            return Failure<PackPublicationResult>(
                workspaceResult.Error ?? "Unable to create a private OCI publish workspace."
            );
        }

        using (workspace)
        {
            var archivePath = fileSystem.Path.Combine(workspace.Path, "pack.zip");
            var archive = await CreateArchiveAsync(
                packDirectory,
                archivePath,
                effectiveResourceLimits,
                cancellationToken
            );
            if (archive.Value is not { } content)
            {
                return Failure<PackPublicationResult>(
                    archive.Error ?? "Unable to create the OCI pack archive.",
                    archive.ErrorKind
                );
            }

            var snapshotDirectory = fileSystem.Path.Combine(workspace.Path, "pack");
            var validation = await ValidateArchiveAsync(
                projectDirectory,
                archivePath,
                snapshotDirectory,
                effectiveResourceLimits,
                allowHiddenCharacters,
                cancellationToken
            );
            if (validation.Value is not { } manifest)
            {
                return Failure<PackPublicationResult>(
                    validation.Error ?? "The pack is not valid for publication."
                );
            }

            var sourceMetadata = await ReadSourceMetadataAsync(packDirectory, cancellationToken);
            return await PublishValidatedPackAsync(
                projectDirectory,
                ociSource,
                manifest,
                archivePath,
                content,
                sourceMetadata,
                cancellationToken
            );
        }
    }

    private async Task<ManifestOperationResult<OciBlobTransfer>> CreateArchiveAsync(
        string packDirectory,
        string archivePath,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using var archive = fileSystem.File.Open(
                archivePath,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None
            );
            var created = await OciPackArchive.CreateAsync(
                fileSystem,
                packDirectory,
                archive,
                cancellationToken,
                OciPackArchive.Limits.From(resourceLimits)
            );
            await archive.FlushAsync(cancellationToken);
            return created;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<OciBlobTransfer>.Failure(
                $"Unable to create the OCI pack archive: {exception.Message}"
            );
        }
    }

    private async Task<ManifestOperationResult<PackManifest>> ValidateArchiveAsync(
        string projectDirectory,
        string archivePath,
        string snapshotDirectory,
        ResourceLimits resourceLimits,
        bool allowHiddenCharacters,
        CancellationToken cancellationToken
    )
    {
        ManifestOperationResult<IReadOnlyList<string>> extraction;
        try
        {
            await using var archive = fileSystem.File.OpenRead(archivePath);
            extraction = await OciPackArchive.ExtractAsync(
                fileSystem,
                archive,
                snapshotDirectory,
                cancellationToken,
                OciPackArchive.Limits.From(resourceLimits)
            );
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<PackManifest>.Failure(
                $"Unable to validate the OCI pack archive: {exception.Message}"
            );
        }

        if (extraction.Value is not { } sourceFiles)
        {
            return ManifestOperationResult<PackManifest>.Failure(
                extraction.Error ?? "The OCI pack archive contains unsafe content."
            );
        }

        var loadedManifest = await packManifestStore.LoadAsync(
            snapshotDirectory,
            resourceLimits.PackManifestBytes
        );
        if (loadedManifest.Value is not { } manifest)
        {
            return ManifestOperationResult<PackManifest>.Failure(
                loadedManifest.Error ?? "The archive does not contain a valid root pack.yml."
            );
        }

        var issues = await PackManifestValidator.ValidateAsync(manifest, sourceFiles);
        if (issues.Count > 0)
        {
            return ManifestOperationResult<PackManifest>.Failure(
                $"Invalid pack content: {string.Join(" ", issues)}"
            );
        }

        var externalValidation = await authoringValidationService.ValidateExternalSourcesAsync(
            projectDirectory,
            snapshotDirectory,
            manifest,
            resourceLimits,
            allowHiddenCharacters
        );
        return externalValidation.IsSuccess
            ? ManifestOperationResult<PackManifest>.Success(manifest)
            : ManifestOperationResult<PackManifest>.Failure(
                externalValidation.Error ?? "Pack external-source validation failed."
            );
    }

    private async Task<ManifestOperationResult<PackPublicationResult>> PublishValidatedPackAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PackManifest pack,
        string archivePath,
        OciBlobTransfer content,
        (string? Source, string? Revision) sourceMetadata,
        CancellationToken cancellationToken
    )
    {
        _progress.SetPhase(SourcePhase.CheckOciPublication);
        var targetResult = CreateTarget(fileSystem, projectDirectory, source, pack);
        if (targetResult.Value is not { } target)
        {
            return Failure<PackPublicationResult>(
                targetResult.Error ?? $"Pack '{pack.Id}@{pack.Version}' has an invalid OCI target."
            );
        }

        var location = new OciPackRedirectStore.Location(
            target.Context.Registry,
            target.Context.PartitionId
        );
        var redirectPlan = await _redirectPublisher.PlanAsync(
            projectDirectory,
            source,
            location,
            pack,
            target.Tag,
            cancellationToken
        );
        if (redirectPlan.Value is not { } redirects)
        {
            return Failure<PackPublicationResult>(redirectPlan.Error!);
        }

        var published = await PublishReleaseAsync(
            projectDirectory,
            source,
            pack,
            target,
            archivePath,
            content,
            sourceMetadata,
            cancellationToken
        );
        if (published.Value is not { } publication)
        {
            return published;
        }

        _progress.SetPhase(SourcePhase.UploadOciPublication, total: null);
        return await _redirectPublisher.PublishAsync(
            projectDirectory,
            source,
            location,
            pack,
            redirects,
            publication,
            cancellationToken
        );
    }

    private async Task<ManifestOperationResult<PackPublicationResult>> PublishReleaseAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PackManifest pack,
        PublishTarget target,
        string archivePath,
        OciBlobTransfer content,
        (string? Source, string? Revision) sourceMetadata,
        CancellationToken cancellationToken
    )
    {
        if (pack.Replaces is { Count: > 0 })
        {
            // A previous run may have published the pack, but not all of its redirects.
            var existing = await FindIdenticalReleaseAsync(
                projectDirectory,
                source,
                pack,
                target,
                content,
                cancellationToken
            );
            if (existing is not null)
            {
                return ManifestOperationResult<PackPublicationResult>.Success(
                    CreatePublicationResult(source, pack, target, existing.Digest)
                );
            }
        }

        var available = await EnsureTagIsAvailableAsync(
            projectDirectory,
            source,
            target.Context,
            target.Repository,
            target.Tag,
            cancellationToken
        );
        if (!available.IsSuccess)
        {
            return Failure<PackPublicationResult>(
                available.Error ?? $"OCI tag '{target.Repository}:{target.Tag}' is unavailable."
            );
        }

        var artifactResult = CreateArtifact(pack, content, sourceMetadata);
        if (artifactResult.Value is not { } artifact)
        {
            return Failure<PackPublicationResult>(
                artifactResult.Error ?? "Unable to create a valid LunaPack OCI manifest."
            );
        }

        var upload = await PushArtifactAsync(
            projectDirectory,
            source,
            target,
            archivePath,
            artifact,
            cancellationToken
        );
        if (!upload.IsSuccess)
        {
            return Failure<PackPublicationResult>(
                upload.Error ?? $"Unable to publish OCI release '{target.Repository}:{target.Tag}'."
            );
        }

        _progress.SetPhase(SourcePhase.VerifyOciPublication, total: null);
        return await VerifyPublicationAsync(
            projectDirectory,
            source,
            pack,
            target,
            artifact.ManifestDescriptor,
            cancellationToken
        );
    }

    private static ManifestOperationResult<PublishTarget> CreateTarget(
        IFileSystem fileSystem,
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PackManifest pack
    )
    {
        var context = CreateContext(fileSystem, projectDirectory, source);
        if (context.Value is not { } publishContext)
        {
            return ManifestOperationResult<PublishTarget>.Failure(
                context.Error ?? $"OCI source '{source.Name}' is invalid."
            );
        }

        var repository = OciRepositoryTagMapper.CreateRepository(source, pack.Id);
        var tag = OciRepositoryTagMapper.CreateTag(pack.Version);
        return repository.Value is { } repositoryName && tag.Value is { } versionTag
            ? ManifestOperationResult<PublishTarget>.Success(
                new PublishTarget(publishContext, repositoryName, versionTag)
            )
            : ManifestOperationResult<PublishTarget>.Failure(
                repository.Error
                    ?? tag.Error
                    ?? $"Pack '{pack.Id}@{pack.Version}' cannot be represented as an OCI reference."
            );
    }

    private static ManifestOperationResult<PreparedArtifact> CreateArtifact(
        PackManifest pack,
        OciBlobTransfer content,
        (string? Source, string? Revision) sourceMetadata
    )
    {
        var (configContent, configDescriptor) = OciPackArtifact.CreateConfig(pack);
        var contentDescriptor = new OciRegistryDescriptor(
            OciPackMediaTypes.ContentZip,
            content.Sha256Digest,
            content.BytesWritten
        );
        var manifest = OciPackArtifact.CreateManifest(
            pack,
            configDescriptor,
            contentDescriptor,
            sourceMetadata.Source,
            sourceMetadata.Revision
        );
        if (!manifest.IsSuccess)
        {
            return ManifestOperationResult<PreparedArtifact>.Failure(
                manifest.Error ?? "Unable to create a valid LunaPack OCI manifest."
            );
        }

        var (artifactContent, artifactDescriptor) = manifest.Value;
        return ManifestOperationResult<PreparedArtifact>.Success(
            new PreparedArtifact(
                configContent,
                configDescriptor,
                contentDescriptor,
                artifactContent,
                artifactDescriptor
            )
        );
    }

    private async Task<ManifestOperationResult<bool>> PushArtifactAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PublishTarget target,
        string archivePath,
        PreparedArtifact artifact,
        CancellationToken cancellationToken
    )
    {
        _progress.SetPhase(SourcePhase.UploadOciPublication, total: 3);
        var configPush = await PushConfigAsync(
            projectDirectory,
            source,
            target.Context,
            target.Repository,
            artifact.ConfigContent,
            artifact.ConfigDescriptor,
            cancellationToken
        );
        if (configPush.Failure is { } configFailure)
        {
            return ManifestOperationResult<bool>.Failure(
                FormatFailure(
                    source,
                    target.Repository,
                    "Unable to upload pack metadata",
                    configFailure
                )
            );
        }

        _progress.SetCompleted(1);
        var contentPush = await PushContentAsync(
            projectDirectory,
            source,
            target.Context,
            target.Repository,
            archivePath,
            artifact.ContentDescriptor,
            cancellationToken
        );
        if (contentPush.Failure is { } contentFailure)
        {
            return ManifestOperationResult<bool>.Failure(
                FormatFailure(
                    source,
                    target.Repository,
                    "Unable to upload pack content",
                    contentFailure
                )
            );
        }

        _progress.SetCompleted(2);
        var manifestPush = await PushManifestAsync(
            projectDirectory,
            source,
            target.Context,
            target.Repository,
            target.Tag,
            artifact.ManifestContent,
            artifact.ManifestDescriptor,
            cancellationToken
        );
        return manifestPush.Failure is { } manifestFailure
            ? ManifestOperationResult<bool>.Failure(
                FormatFailure(
                    source,
                    target.Repository,
                    "Unable to publish pack manifest",
                    manifestFailure
                )
            )
            : ManifestOperationResult<bool>.Success(true);
    }

    private async Task<ManifestOperationResult<PackPublicationResult>> VerifyPublicationAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PackManifest pack,
        PublishTarget target,
        OciRegistryDescriptor expectedManifest,
        CancellationToken cancellationToken
    )
    {
        var completion = await ResolveManifestAsync(
            projectDirectory,
            source,
            target.Context,
            target.Repository,
            target.Tag,
            cancellationToken
        );
        if (completion.Value is not { } publishedDescriptor)
        {
            return Failure<PackPublicationResult>(
                FormatFailure(
                    source,
                    target.Repository,
                    "Unable to verify publication completion",
                    completion.Failure
                )
            );
        }

        if (
            !string.Equals(
                publishedDescriptor.Digest,
                expectedManifest.Digest,
                StringComparison.Ordinal
            )
        )
        {
            return Failure<PackPublicationResult>(
                $"OCI source '{source.Name}' reported a different digest for '{target.Repository}:{target.Tag}' after publishing."
            );
        }

        return ManifestOperationResult<PackPublicationResult>.Success(
            CreatePublicationResult(source, pack, target, publishedDescriptor.Digest)
        );
    }

    private static PackPublicationResult CreatePublicationResult(
        ProjectConfiguration.OciSource source,
        PackManifest pack,
        PublishTarget target,
        string manifestDigest
    ) =>
        new(
            pack.Id,
            pack.Version,
            source.Name,
            $"{new Uri(target.Context.RegistryUrl).Authority}/{target.Repository}:{target.Tag}",
            manifestDigest
        );

    /// <summary>
    /// Finds a published release with the same content. Its metadata must identify this pack, so a
    /// redirect never leads to an unusable release.
    /// </summary>
    private async Task<OciRegistryDescriptor?> FindIdenticalReleaseAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PackManifest pack,
        PublishTarget target,
        OciBlobTransfer content,
        CancellationToken cancellationToken
    )
    {
        var existing = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
                registryClient.FetchManifestAsync(
                    target.Context.Registry,
                    target.Repository,
                    target.Tag,
                    credential,
                    target.Context.PartitionId,
                    cancellationToken
                ),
            cancellationToken
        );
        if (
            existing.Value is not { } manifest
            || OciPackArtifact.ReadManifest(manifest.Content).Value is not { } artifact
            || !string.Equals(
                artifact.Content.Digest,
                content.Sha256Digest,
                StringComparison.Ordinal
            )
        )
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var fetched = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
            {
                buffer.SetLength(0);
                return registryClient.FetchBlobAsync(
                    target.Context.Registry,
                    target.Repository,
                    artifact.Config,
                    buffer,
                    OciDistributionRegistryClient.MaximumMetadataBytes,
                    credential,
                    target.Context.PartitionId,
                    cancellationToken
                );
            },
            cancellationToken
        );
        return
            fetched.IsSuccess
            && OciPackArtifact.ReadConfig(buffer.ToArray(), artifact).Value is { } config
            && OciPackArtifact.ValidateReleaseIdentity(config, pack.Id, target.Tag).IsSuccess
            ? manifest.Descriptor
            : null;
    }

    private async Task<ManifestOperationResult<bool>> EnsureTagIsAvailableAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PublishContext context,
        string repository,
        string tag,
        CancellationToken cancellationToken
    )
    {
        var current = await ResolveManifestAsync(
            projectDirectory,
            source,
            context,
            repository,
            tag,
            cancellationToken
        );
        if (current.Value is not null)
        {
            return ManifestOperationResult<bool>.Failure(
                $"OCI release '{repository}:{tag}' already exists. Increment the pack version; published releases are immutable."
            );
        }

        return current.Failure?.Kind == OciRegistryFailureKind.NotFound
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                FormatFailure(
                    source,
                    repository,
                    $"Unable to check whether OCI release '{tag}' already exists",
                    current.Failure
                )
            );
    }

    private async Task<OciRegistryResult<OciRegistryUnit>> PushConfigAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PublishContext context,
        string repository,
        byte[] content,
        OciRegistryDescriptor descriptor,
        CancellationToken cancellationToken
    )
    {
        await using var stream = new MemoryStream(content, writable: false);
        return await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
            {
                stream.Position = 0;
                return registryClient.PushBlobAsync(
                    context.Registry,
                    repository,
                    descriptor,
                    stream,
                    credential,
                    context.PartitionId,
                    cancellationToken
                );
            },
            cancellationToken
        );
    }

    private async Task<OciRegistryResult<OciRegistryUnit>> PushContentAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PublishContext context,
        string repository,
        string archivePath,
        OciRegistryDescriptor descriptor,
        CancellationToken cancellationToken
    )
    {
        await using var stream = fileSystem.File.OpenRead(archivePath);
        return await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
            {
                stream.Position = 0;
                return registryClient.PushBlobAsync(
                    context.Registry,
                    repository,
                    descriptor,
                    stream,
                    credential,
                    context.PartitionId,
                    cancellationToken
                );
            },
            cancellationToken
        );
    }

    private async Task<OciRegistryResult<OciRegistryUnit>> PushManifestAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PublishContext context,
        string repository,
        string tag,
        byte[] content,
        OciRegistryDescriptor descriptor,
        CancellationToken cancellationToken
    )
    {
        await using var stream = new MemoryStream(content, writable: false);
        return await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
            {
                stream.Position = 0;
                return registryClient.PushManifestAsync(
                    context.Registry,
                    repository,
                    descriptor,
                    stream,
                    tag,
                    credential,
                    context.PartitionId,
                    cancellationToken
                );
            },
            cancellationToken
        );
    }

    private Task<OciRegistryResult<OciRegistryDescriptor>> ResolveManifestAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        PublishContext context,
        string repository,
        string reference,
        CancellationToken cancellationToken
    ) =>
        credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
                registryClient.ResolveManifestAsync(
                    context.Registry,
                    repository,
                    reference,
                    credential,
                    context.PartitionId,
                    cancellationToken
                ),
            cancellationToken
        );

    private static ManifestOperationResult<PublishContext> CreateContext(
        IFileSystem fileSystem,
        string projectDirectory,
        ProjectConfiguration.OciSource source
    )
    {
        var location = SourceIdentityNormalizer.NormalizeOciLocation(source.Url, source.Path);
        if (!location.IsSuccess)
        {
            return ManifestOperationResult<PublishContext>.Failure(
                location.Error ?? $"OCI source '{source.Name}' is invalid."
            );
        }

        var credentialIdentity = OciSourceCredentialIdentity.Create(
            fileSystem,
            projectDirectory,
            source
        );
        return credentialIdentity.Value is { } partitionId
            ? ManifestOperationResult<PublishContext>.Success(
                new PublishContext(new Uri(location.Value.Url), location.Value.Url, partitionId)
            )
            : ManifestOperationResult<PublishContext>.Failure(
                credentialIdentity.Error ?? $"OCI source '{source.Name}' is invalid."
            );
    }

    private async Task<(string? Source, string? Revision)> ReadSourceMetadataAsync(
        string packDirectory,
        CancellationToken cancellationToken
    )
    {
        var sourceTask = gitProcessRunner.RunAsync(
            ["-C", packDirectory, "remote", "get-url", "origin"],
            _sourceMetadataTimeout,
            cancellationToken
        );
        var revisionTask = gitProcessRunner.RunAsync(
            ["-C", packDirectory, "rev-parse", "HEAD"],
            _sourceMetadataTimeout,
            cancellationToken
        );
        var results = await Task.WhenAll(sourceTask, revisionTask);
        cancellationToken.ThrowIfCancellationRequested();

        return (
            NormalizeSourceAnnotation(results[0].Value?.StandardOutput),
            NormalizeRevision(results[1].Value?.StandardOutput)
        );
    }

    private static string? NormalizeSourceAnnotation(string? value)
    {
        if (
            string.IsNullOrWhiteSpace(value)
            || value.Length > 4096
            || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var remote)
            || !string.Equals(remote.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(remote.Scheme, "ssh", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(remote.Host)
            || string.Equals(remote.AbsolutePath, "/", StringComparison.Ordinal)
        )
        {
            return null;
        }

        var sanitizedRemote = new UriBuilder(remote)
        {
            UserName = string.Empty,
            Password = string.Empty,
            Query = string.Empty,
            Fragment = string.Empty,
        };
        var source = sanitizedRemote.Uri.GetLeftPart(UriPartial.Path);
        return source.Length <= 2048 ? source : null;
    }

    private static string? NormalizeRevision(string? value)
    {
        var revision = value?.Trim();
        return revision is { Length: 40 or 64 } && revision.All(char.IsAsciiHexDigit)
            ? revision.ToLowerInvariant()
            : null;
    }

    private static string FormatFailure(
        ProjectConfiguration.OciSource source,
        string repository,
        string operation,
        OciRegistryFailure? failure
    ) =>
        $"OCI source '{source.Name}' repository '{repository}': {operation}. {failure?.Message ?? "The registry operation failed."}";

    private static ManifestOperationResult<T> Failure<T>(string message) =>
        ManifestOperationResult<T>.Failure(message);

    private static ManifestOperationResult<T> Failure<T>(
        string message,
        ManifestOperationErrorKind errorKind
    ) => ManifestOperationResult<T>.Failure(message, errorKind);

    private sealed record PublishContext(Uri Registry, string RegistryUrl, string PartitionId);

    private sealed record PublishTarget(PublishContext Context, string Repository, string Tag);

    private sealed record PreparedArtifact(
        byte[] ConfigContent,
        OciRegistryDescriptor ConfigDescriptor,
        OciRegistryDescriptor ContentDescriptor,
        byte[] ManifestContent,
        OciRegistryDescriptor ManifestDescriptor
    );
}
