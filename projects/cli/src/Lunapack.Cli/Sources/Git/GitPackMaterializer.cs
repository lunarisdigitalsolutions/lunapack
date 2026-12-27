using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Cache.PackContent;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitPackMaterializer(
    IFileSystem fileSystem,
    IGitProcessRunner processRunner,
    CliConsole console,
    GitTransportPolicy transportPolicy,
    IOperationSnapshotSecurity? snapshotSecurity = null,
    OciPackSource? ociPackSource = null,
    PackManifestStore? packManifestStore = null,
    PackContentCache? packContentCache = null
)
{
    private const int DefaultTimeoutSeconds = 300;
    private readonly IOperationSnapshotSecurity _snapshotSecurity = snapshotSecurity
        ?? new OperationSnapshotSecurity();
    private readonly OciPackSource? _ociPackSource = ociPackSource;
    private readonly PackManifestStore _packManifestStore = packManifestStore ?? new(fileSystem);
    private readonly PackContentCache _packContentCache = packContentCache ?? new(fileSystem);

    public async Task<ManifestOperationResult<GitPackMaterialization>> MaterializeAsync(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        LunapackTemporaryWorkspace? workspace = null;
        var workspaceTransferred = false;
        try
        {
            workspace = LunapackTemporaryWorkspace.Create(
                fileSystem,
                CacheLocationKind.Operations,
                PrepareForDelete,
                cancellationToken
            );
            _snapshotSecurity.ApplyDirectory(workspace.Path);
            var materialized = await MaterializeGraphAsync(
                projectDirectory,
                graph,
                configuration,
                workspace.Path,
                effectiveResourceLimits,
                workspace,
                cancellationToken
            );
            workspaceTransferred = materialized.Value is not null;
            return materialized;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<GitPackMaterialization>.Failure(
                $"Unable to create Git materialization workspace: {exception.Message}"
            );
        }
        finally
        {
            if (!workspaceTransferred)
            {
                workspace?.Dispose();
            }
        }
    }

    private async Task<ManifestOperationResult<GitPackMaterialization>> MaterializeGraphAsync(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        string workspace,
        ResourceLimits resourceLimits,
        LunapackTemporaryWorkspace workspaceLease,
        CancellationToken cancellationToken
    )
    {
        var snapshotter = new OperationPackSnapshotter(fileSystem, _snapshotSecurity, console);
        var materializedPacks = new List<DiscoveredPack>(graph.Packs.Count);
        foreach (var pack in graph.Packs)
        {
            var sourcePackResult = await MaterializeSourcePackAsync(
                projectDirectory,
                pack,
                configuration,
                workspace,
                materializedPacks.Count,
                resourceLimits,
                cancellationToken
            );
            if (sourcePackResult.Value is not { } sourcePack)
            {
                return ManifestOperationResult<GitPackMaterialization>.Failure(
                    sourcePackResult.Error ?? "Unable to materialize Git pack."
                );
            }

            var snapshotRoot = fileSystem.Path.Combine(
                workspace,
                "snapshots",
                materializedPacks.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            );
            var snapshot = snapshotter.Snapshot(sourcePack, snapshotRoot, resourceLimits);
            if (snapshot.Value is not { } snapshottedPack)
            {
                return ManifestOperationResult<GitPackMaterialization>.Failure(
                    snapshot.Error ?? "Unable to snapshot resolved pack."
                );
            }

            materializedPacks.Add(snapshottedPack);
        }

        return ManifestOperationResult<GitPackMaterialization>.Success(
            new GitPackMaterialization(
                new ResolvedPackGraph(materializedPacks, graph.RootPackIds),
                workspaceLease
            )
        );
    }

    private async Task<ManifestOperationResult<DiscoveredPack>> MaterializeSourcePackAsync(
        string projectDirectory,
        DiscoveredPack pack,
        ProjectConfiguration configuration,
        string workspace,
        int packIndex,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        if (pack.GitSource is { } gitSource)
        {
            var configuredSource = FindConfiguredSource(configuration, gitSource);
            if (configuredSource is null)
            {
                return ManifestOperationResult<DiscoveredPack>.Failure(
                    $"The Git source is not configured for pack '{pack.Manifest.Id}'."
                );
            }

            var authorization = await transportPolicy.AuthorizeAsync(
                projectDirectory,
                configuredSource.Url,
                configuredSource.Name
            );
            if (!authorization.IsSuccess)
            {
                return ManifestOperationResult<DiscoveredPack>.Failure(
                    authorization.Error
                        ?? $"Unable to authorize Git source '{configuredSource.Name}'."
                );
            }
            var transportMode = authorization.Value;

            var gitWorkspace = fileSystem.Path.Combine(
                workspace,
                "git",
                packIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
            );
            return await MaterializePackAsync(
                pack,
                gitSource,
                configuredSource,
                gitWorkspace,
                transportMode,
                resourceLimits,
                cancellationToken
            );
        }

        if (pack.OciSource is { } ociProvenance)
        {
            return await MaterializeOciPackAsync(
                projectDirectory,
                pack,
                ociProvenance,
                configuration,
                workspace,
                packIndex,
                resourceLimits,
                cancellationToken
            );
        }

        return ManifestOperationResult<DiscoveredPack>.Success(pack);
    }

    private async Task<ManifestOperationResult<DiscoveredPack>> MaterializeOciPackAsync(
        string projectDirectory,
        DiscoveredPack pack,
        OciSourceProvenance provenance,
        ProjectConfiguration configuration,
        string workspace,
        int packIndex,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        if (_ociPackSource is null)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                $"OCI source materialization is unavailable for pack '{pack.Manifest.Id}'."
            );
        }

        var source = FindConfiguredOciSource(configuration, pack);
        if (source is null)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                $"OCI source for pack '{pack.Manifest.Id}' is not configured."
            );
        }

        var identity = ValidateOciSourceIdentity(source, pack, provenance);
        if (!identity.IsSuccess)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                identity.Error ?? $"OCI source identity changed for pack '{pack.Manifest.Id}'."
            );
        }

        var ociWorkspace = fileSystem.Path.Combine(
            workspace,
            "oci",
            packIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
        );
        fileSystem.Directory.CreateDirectory(ociWorkspace);
        var release = await _ociPackSource.FetchReleaseAsync(
            projectDirectory,
            source,
            provenance.Repository,
            pack.Manifest.Id,
            provenance.Tag,
            ociWorkspace,
            provenance.ManifestDigest,
            provenance.ContentDigest,
            resourceLimits,
            cancellationToken
        );
        if (release.Value is not { } materializedRelease)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                release.Error
                    ?? $"Unable to retrieve locked OCI pack '{pack.Manifest.Id}@{pack.Manifest.Version}'."
            );
        }

        if (
            !string.Equals(
                materializedRelease.Manifest.Id,
                pack.Manifest.Id,
                StringComparison.Ordinal
            )
            || !string.Equals(
                materializedRelease.Manifest.Version,
                pack.Manifest.Version,
                StringComparison.Ordinal
            )
        )
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                $"OCI release metadata changed for pack '{pack.Manifest.Id}@{pack.Manifest.Version}'."
            );
        }

        return ManifestOperationResult<DiscoveredPack>.Success(
            pack with
            {
                SourcePath = ociWorkspace,
                PackDirectory = materializedRelease.PackDirectory,
                OciSource = materializedRelease.Provenance,
            }
        );
    }

    private static ManifestOperationResult<bool> ValidateOciSourceIdentity(
        ProjectConfiguration.OciSource source,
        DiscoveredPack pack,
        OciSourceProvenance provenance
    )
    {
        var location = SourceIdentityNormalizer.NormalizeOciLocation(source.Url, source.Path);
        var repository = OciRepositoryTagMapper.CreateRepository(source, pack.Manifest.Id);
        var tag = OciRepositoryTagMapper.CreateTag(pack.Manifest.Version);
        var matches =
            location.IsSuccess
            && repository.IsSuccess
            && tag.IsSuccess
            && string.Equals(location.Value.Url, provenance.RegistryUrl, StringComparison.Ordinal)
            && string.Equals(repository.Value, provenance.Repository, StringComparison.Ordinal)
            && string.Equals(tag.Value, provenance.Tag, StringComparison.Ordinal);
        return matches
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                $"OCI source identity or version changed for pack '{pack.Manifest.Id}'."
            );
    }

    private static ProjectConfiguration.OciSource? FindConfiguredOciSource(
        ProjectConfiguration configuration,
        DiscoveredPack pack
    ) =>
        configuration
            .Sources.OfType<ProjectConfiguration.OciSource>()
            .SingleOrDefault(source =>
                ConfiguredSourceIdentity.Create(source) == pack.SourceIdentity
            );

    private Task<ManifestOperationResult<DiscoveredPack>> MaterializePackAsync(
        DiscoveredPack pack,
        GitSourceProvenance gitSource,
        ProjectConfiguration.GitSource source,
        string workspace,
        GitTransportMode transportMode,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    ) =>
        console.SourceProgress.TrackAsync(
            source.Name,
            SourcePhase.ValidateGitContent,
            () =>
                MaterializeGitPackAsync(
                    pack,
                    gitSource,
                    source,
                    workspace,
                    transportMode,
                    resourceLimits,
                    cancellationToken
                ),
            cancellationToken
        );

    private async Task<ManifestOperationResult<DiscoveredPack>> MaterializeGitPackAsync(
        DiscoveredPack pack,
        GitSourceProvenance gitSource,
        ProjectConfiguration.GitSource source,
        string workspace,
        GitTransportMode transportMode,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        var cacheIdentity = CreateGitCacheIdentity(pack, gitSource);
        fileSystem.Directory.CreateDirectory(workspace);
        if (!cacheIdentity.IsSuccess)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                cacheIdentity.Error ?? "Unable to create the Git pack cache identity."
            );
        }

        var restored = _packContentCache.Restore(
            cacheIdentity.Value!,
            workspace,
            resourceLimits,
            cancellationToken
        );
        if (!restored.IsSuccess)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(restored.Error!);
        }

        if (restored.Value is { } restoredPackDirectory)
        {
            var hit = await VerifyMaterializedManifestAsync(
                pack,
                gitSource,
                restoredPackDirectory,
                resourceLimits,
                cancellationToken
            );
            if (hit.IsSuccess)
            {
                return ManifestOperationResult<DiscoveredPack>.Success(
                    pack with
                    {
                        SourcePath = restoredPackDirectory,
                        PackDirectory = restoredPackDirectory,
                    }
                );
            }

            var invalidation = _packContentCache.Invalidate(
                cacheIdentity.Value!,
                resourceLimits,
                cancellationToken
            );
            if (!invalidation.IsSuccess)
            {
                return ManifestOperationResult<DiscoveredPack>.Failure(invalidation.Error!);
            }
        }

        return await MaterializeGitCacheMissAsync(
            pack,
            gitSource,
            source,
            workspace,
            transportMode,
            cacheIdentity.Value!,
            resourceLimits,
            cancellationToken
        );
    }

    private async Task<ManifestOperationResult<DiscoveredPack>> MaterializeGitCacheMissAsync(
        DiscoveredPack pack,
        GitSourceProvenance gitSource,
        ProjectConfiguration.GitSource source,
        string workspace,
        GitTransportMode transportMode,
        PackContentCacheIdentity cacheIdentity,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        console.SourceProgress.SetPhase(SourcePhase.FetchGitContent);
        var repositoryWorkspace = fileSystem.Path.Combine(workspace, "repository");
        var preparation = await PreparePackWorkspaceAsync(
            pack,
            gitSource,
            source,
            repositoryWorkspace,
            GetTimeout(source),
            transportMode,
            cancellationToken
        );
        if (!preparation.IsSuccess)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                preparation.Error ?? "Git pack materialization failed."
            );
        }

        console.SourceProgress.SetPhase(SourcePhase.ValidateGitContent);
        var packDirectory = GetPackDirectory(repositoryWorkspace, pack.RepositoryPath);
        var verification = await VerifyMaterializedManifestAsync(
            pack,
            gitSource,
            packDirectory,
            resourceLimits,
            cancellationToken
        );
        if (!verification.IsSuccess)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                verification.Error!,
                verification.ErrorKind
            );
        }

        var publication = _packContentCache.PublishReplacing(
            cacheIdentity,
            packDirectory,
            resourceLimits,
            cancellationToken
        );
        if (!publication.IsSuccess)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(publication.Error!);
        }

        return ManifestOperationResult<DiscoveredPack>.Success(
            pack with
            {
                SourcePath = repositoryWorkspace,
                PackDirectory = packDirectory,
            }
        );
    }

    private static TimeSpan GetTimeout(ProjectConfiguration.GitSource source) =>
        TimeSpan.FromSeconds(source.TimeoutSeconds ?? DefaultTimeoutSeconds);

    private async Task<ManifestOperationResult<bool>> VerifyMaterializedManifestAsync(
        DiscoveredPack pack,
        GitSourceProvenance gitSource,
        string packDirectory,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        var loadedManifest = await _packManifestStore.LoadAsync(
            packDirectory,
            resourceLimits.PackManifestBytes
        );
        if (loadedManifest.Value is not { } checkedOutManifest)
        {
            return ManifestOperationResult<bool>.Failure(
                loadedManifest.Error ?? "Unable to verify materialized Git pack manifest.",
                loadedManifest.ErrorKind
            );
        }

        if (!HaveEquivalentManifest(pack.DeclaredManifest ?? pack.Manifest, checkedOutManifest))
        {
            return ManifestOperationResult<bool>.Failure(
                $"Materialized pack '{pack.Manifest.Id}@{pack.Manifest.Version}' does not match the manifest resolved from Git commit '{gitSource.ResolvedCommit}'.",
                ManifestOperationErrorKind.SourceIntegrityMismatch
            );
        }

        var files = new List<string>();
        foreach (
            var path in fileSystem.Directory.EnumerateFiles(
                packDirectory,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (files.Count >= resourceLimits.FilesPerPack)
            {
                return ManifestOperationResult<bool>.Failure(
                    $"Git pack content exceeds its {resourceLimits.FilesPerPack} file limit.",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            files.Add(fileSystem.Path.GetRelativePath(packDirectory, path).Replace('\\', '/'));
        }

        var issues = await PackManifestValidator.ValidateAsync(checkedOutManifest, files);
        return issues.Count == 0
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(string.Join(" ", issues));
    }

    private static ManifestOperationResult<PackContentCacheIdentity> CreateGitCacheIdentity(
        DiscoveredPack pack,
        GitSourceProvenance provenance
    )
    {
        var normalized = SourceIdentityNormalizer.CreateGit(provenance.Url, null, provenance.Path);
        if (!normalized.IsSuccess || normalized.Value is null)
        {
            return ManifestOperationResult<PackContentCacheIdentity>.Failure(
                normalized.Error ?? "Unable to normalize the Git source identity."
            );
        }

        var manifestIdentity = Convert
            .ToHexString(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(
                        JsonSerializer.Serialize(
                            pack.DeclaredManifest ?? pack.Manifest,
                            LunapackJsonContext.Default.PackManifest
                        )
                    )
                )
            )
            .ToLowerInvariant();
        return ManifestOperationResult<PackContentCacheIdentity>.Success(
            new(
                PackContentCacheProvider.Git,
                normalized.Value.Value,
                provenance.ResolvedCommit,
                pack.RepositoryPath ?? ".",
                manifestIdentity
            )
        );
    }

    private async Task<ManifestOperationResult<bool>> PreparePackWorkspaceAsync(
        DiscoveredPack pack,
        GitSourceProvenance gitSource,
        ProjectConfiguration.GitSource source,
        string workspace,
        TimeSpan timeout,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        var gitDirectory = workspace + ".git-metadata";
        var commands = new[]
        {
            (
                new[] { "init", "--quiet", $"--separate-git-dir={gitDirectory}", workspace },
                GitTransportMode.SecureOnly,
                (string?)null,
                SourcePhase.FetchGitContent
            ),
            (
                ["-C", workspace, "remote", "add", "--", "origin", gitSource.Url],
                GitTransportMode.SecureOnly,
                null,
                SourcePhase.FetchGitContent
            ),
            (
                [
                    "-C",
                    workspace,
                    "fetch",
                    "--depth=1",
                    "--filter=blob:none",
                    "origin",
                    gitSource.ResolvedCommit,
                ],
                transportMode,
                gitSource.Url,
                SourcePhase.FetchGitContent
            ),
            (
                [
                    "-C",
                    workspace,
                    "sparse-checkout",
                    "set",
                    "--no-cone",
                    "--",
                    CreateSparsePattern(pack.RepositoryPath),
                ],
                GitTransportMode.SecureOnly,
                null,
                SourcePhase.CheckoutGitContent
            ),
            (
                new[] { "-C", workspace, "checkout", "--quiet", "--detach", "FETCH_HEAD" },
                transportMode,
                gitSource.Url,
                SourcePhase.CheckoutGitContent
            ),
        };

        foreach (var (command, commandTransportMode, repositoryUrl, phase) in commands)
        {
            console.SourceProgress.SetPhase(phase);
            var result = await processRunner.RunAsync(
                command,
                timeout,
                commandTransportMode,
                repositoryUrl,
                cancellationToken
            );
            if (!result.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(
                    GitSourceFailureFormatter.Format(
                        source.Name,
                        result.Error,
                        "Git pack materialization failed."
                    )
                );
            }
        }

        var isolated = RemoveGitMetadataPointer(workspace);
        return isolated.IsSuccess
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                isolated.Error ?? "Unable to isolate Git repository metadata."
            );
    }

    private ManifestOperationResult<bool> RemoveGitMetadataPointer(string workspace)
    {
        var gitMetadataPointer = fileSystem.Path.Combine(workspace, ".git");
        if (fileSystem.Directory.Exists(gitMetadataPointer))
        {
            return ManifestOperationResult<bool>.Failure(
                "Unable to isolate Git repository metadata: expected a separate Git metadata pointer."
            );
        }

        try
        {
            if (fileSystem.File.Exists(gitMetadataPointer))
            {
                fileSystem.File.Delete(gitMetadataPointer);
            }

            return ManifestOperationResult<bool>.Success(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Unable to isolate Git repository metadata for pack materialization: {exception.Message}"
            );
        }
    }

    private static bool HaveEquivalentManifest(PackManifest expected, PackManifest actual)
    {
        var expectedNode = JsonNode.Parse(
            JsonSerializer.Serialize(expected, LunapackJsonContext.Default.PackManifest)
        );
        var actualNode = JsonNode.Parse(
            JsonSerializer.Serialize(actual, LunapackJsonContext.Default.PackManifest)
        );
        return JsonNode.DeepEquals(expectedNode, actualNode);
    }

    private static ProjectConfiguration.GitSource? FindConfiguredSource(
        ProjectConfiguration configuration,
        GitSourceProvenance gitSource
    ) =>
        configuration
            .Sources.OfType<ProjectConfiguration.GitSource>()
            .SingleOrDefault(source =>
                string.Equals(source.Url, gitSource.Url, StringComparison.Ordinal)
                && string.Equals(source.Ref, gitSource.Ref, StringComparison.Ordinal)
                && string.Equals(source.Path, gitSource.Path, StringComparison.Ordinal)
            );

    private static string CreateSparsePattern(string? repositoryPath) =>
        string.IsNullOrEmpty(repositoryPath)
        || string.Equals(repositoryPath, ".", StringComparison.Ordinal)
            ? "/*"
            : $"/{repositoryPath.Trim('/')}/**";

    private string GetPackDirectory(string workspace, string? repositoryPath) =>
        string.IsNullOrEmpty(repositoryPath)
        || string.Equals(repositoryPath, ".", StringComparison.Ordinal)
            ? workspace
            : fileSystem.Path.Combine([
                workspace,
                .. repositoryPath.Split('/', StringSplitOptions.RemoveEmptyEntries),
            ]);

    private void PrepareForDelete(string workspace)
    {
        _snapshotSecurity.PrepareForDelete(fileSystem, workspace);
        GitTemporaryWorkspace.Delete(fileSystem, workspace);
    }
}
