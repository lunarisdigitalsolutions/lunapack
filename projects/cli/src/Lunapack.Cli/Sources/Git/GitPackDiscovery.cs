using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Project;
using NuGet.Versioning;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitPackDiscovery(
    IFileSystem fileSystem,
    IGitProcessRunner processRunner,
    GitRefResolver refResolver,
    GitSourceCache cache,
    CliConsole console,
    GitTransportPolicy transportPolicy,
    bool readOnlyProjectCache = false
)
{
    private const int DefaultTimeoutSeconds = 300;
    private const long MaximumEnumerationOutputBytes = 64L * 1024 * 1024;
    private const long MaximumEnumerationRecordBytes = 1L * 1024 * 1024;
    private const long MaximumPrefetchOutputBytes = 64L * 1024;
    private static readonly System.Text.Encoding _manifestEncoding = new System.Text.UTF8Encoding(
        false
    );
    private static ReadOnlySpan<byte> Utf8ByteOrderMark => [0xEF, 0xBB, 0xBF];

    private static readonly IDeserializer _deserializer = new StaticDeserializerBuilder(
        new LunapackYamlContext()
    )
        .IgnoreUnmatchedProperties()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithTypeConverter(new PackParameterYamlTypeConverter())
        .WithTypeConverter(new ScalarValueDictionaryYamlTypeConverter())
        .Build();

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        CancellationToken cancellationToken
    ) =>
        BrowseAsync(projectDirectory, source, sourceOrder, resourceLimits: null, cancellationToken);

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    ) =>
        console.SourceProgress.TrackAsync(
            source.Name,
            SourcePhase.ResolveGitRef,
            () =>
                BrowseCoreAsync(
                    projectDirectory,
                    source,
                    sourceOrder,
                    resourceLimits,
                    cancellationToken
                ),
            cancellationToken
        );

    private async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCoreAsync(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        ResourceLimits? resourceLimits,
        CancellationToken cancellationToken
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        if (!IsSafeRepositoryPath(source.Path))
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                "Git source paths must be repository-relative and must not contain '..'."
            );
        }

        var authorization = await transportPolicy.AuthorizeAsync(
            projectDirectory,
            source.Url,
            source.Name
        );
        if (!authorization.IsSuccess)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                authorization.Error ?? $"Unable to authorize Git source '{source.Name}'."
            );
        }
        var transportMode = authorization.Value;

        var cacheSession = GitSourceCacheSession.Open(
            fileSystem,
            cache,
            projectDirectory,
            source,
            effectiveResourceLimits,
            cancellationToken: cancellationToken
        );
        if (cacheSession.Value is not { } session)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                cacheSession.Error ?? "Unable to prepare the Git source cache."
            );
        }
        using var cacheSessionScope = session;

        var resolution = await refResolver.ResolveAsync(
            source,
            cachedDefaultBranch: null,
            cancellationToken,
            transportMode
        );
        if (resolution.Value is not { } resolvedSource)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                resolution.Error ?? "Unable to resolve Git source."
            );
        }

        if (
            TryReuseCachedCatalog(
                projectDirectory,
                source,
                sourceOrder,
                resolvedSource.ResolvedCommit,
                effectiveResourceLimits,
                resolvedSource
            ) is
            { } cachedCatalog
        )
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(cachedCatalog);
        }

        return await DiscoverAndPersistAsync(
            projectDirectory,
            source,
            sourceOrder,
            resolvedSource,
            effectiveResourceLimits,
            transportMode,
            cancellationToken
        );
    }

    private async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> DiscoverAndPersistAsync(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        GitSourceResolution resolution,
        ResourceLimits resourceLimits,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        var discovered = await DiscoverAsync(
            source,
            resolution.ResolvedCommit,
            resourceLimits,
            transportMode,
            cancellationToken
        );
        if (discovered.Value is not { } packs)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                discovered.Error ?? "Unable to discover Git packs.",
                discovered.ErrorKind
            );
        }

        return PersistDiscoveredCatalog(
            projectDirectory,
            source,
            sourceOrder,
            resolution,
            packs,
            resourceLimits
        );
    }

    // Commits are immutable, so a validated cache entry for the same source identity and
    // resolved commit already describes the catalog; re-enumerating the tree would only
    // repeat network fetches.
    private List<CatalogPack>? TryReuseCachedCatalog(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        string resolvedCommit,
        ResourceLimits resourceLimits,
        GitSourceResolution? resolution = null
    )
    {
        var loaded = cache.Load(projectDirectory, source, resourceLimits);
        if (
            loaded.Value is not { } entry
            || entry.Source != GitSourceCacheIdentity.Create(source)
            || !string.Equals(entry.ResolvedCommit, resolvedCommit, StringComparison.Ordinal)
            || (
                resolution is not null
                && !string.Equals(
                    entry.DefaultBranch,
                    resolution.DefaultBranch,
                    StringComparison.Ordinal
                )
            )
        )
        {
            return null;
        }

        console.Debug(
            $"Reusing cached catalog for Git source '{source.Name}' at commit '{entry.ResolvedCommit}'."
        );
        return CreateCatalog(source, sourceOrder, entry.ResolvedCommit, entry.Packs);
    }

    private List<CatalogPack>? TryReuseCachedCommitCatalog(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        string resolvedCommit,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        var cacheSession = GitSourceCacheSession.Open(
            fileSystem,
            cache,
            projectDirectory,
            source,
            resourceLimits,
            migrateLegacy: !readOnlyProjectCache,
            cancellationToken: cancellationToken
        );
        if (cacheSession.Value is not { } session)
        {
            return null;
        }

        using var cacheSessionScope = session;
        return TryReuseCachedCatalog(
            projectDirectory,
            source,
            sourceOrder,
            resolvedCommit,
            resourceLimits
        );
    }

    private ManifestOperationResult<IReadOnlyList<CatalogPack>> PersistDiscoveredCatalog(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        GitSourceResolution resolution,
        List<GitCachedPack> packs,
        ResourceLimits resourceLimits
    )
    {
        var newEntry = new GitSourceCacheEntry
        {
            Source = GitSourceCacheIdentity.Create(source),
            ResolvedCommit = resolution.ResolvedCommit,
            DefaultBranch = resolution.DefaultBranch,
            Packs = packs,
        };
        var currentEntry = cache.Load(projectDirectory, source, resourceLimits);
        if (
            currentEntry.Value is { } cachedEntry
            && GitSourceCache.AreEquivalent(cachedEntry, newEntry)
        )
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(
                CreateCatalog(source, sourceOrder, resolution.ResolvedCommit, packs)
            );
        }

        var saved = cache.Save(projectDirectory, newEntry, resourceLimits);
        return saved.IsSuccess
            ? ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(
                CreateCatalog(source, sourceOrder, resolution.ResolvedCommit, packs)
            )
            : ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                saved.Error ?? "Unable to persist Git source cache."
            );
    }

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCommitAsync(
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        string resolvedCommit,
        ResourceLimits? resourceLimits = null,
        string? projectDirectory = null,
        CancellationToken cancellationToken = default
    ) =>
        console.SourceProgress.TrackAsync(
            source.Name,
            SourcePhase.ResolveGitRef,
            () =>
                BrowseCommitCoreAsync(
                    source,
                    sourceOrder,
                    resolvedCommit,
                    resourceLimits,
                    projectDirectory,
                    cancellationToken
                ),
            cancellationToken
        );

    private async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCommitCoreAsync(
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        string resolvedCommit,
        ResourceLimits? resourceLimits,
        string? projectDirectory,
        CancellationToken cancellationToken
    )
    {
        if (!IsSafeRepositoryPath(source.Path))
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                "Git source paths must be repository-relative and must not contain '..'."
            );
        }

        if (!GitRefResolver.IsCommit(resolvedCommit))
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                $"Git commit '{resolvedCommit}' is not a full commit identity."
            );
        }

        var authorization = await transportPolicy.AuthorizeAsync(
            projectDirectory ?? fileSystem.Path.GetFullPath("."),
            source.Url,
            source.Name
        );
        if (!authorization.IsSuccess)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                authorization.Error ?? $"Unable to authorize Git source '{source.Name}'."
            );
        }
        var transportMode = authorization.Value;
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var verifiedCommit = await refResolver.ResolveCanonicalRefAsync(
            source.Url,
            resolvedCommit,
            TimeSpan.FromSeconds(source.TimeoutSeconds ?? DefaultTimeoutSeconds),
            cancellationToken,
            transportMode,
            source.Name
        );
        if (verifiedCommit.Value is not { } canonicalCommit)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                verifiedCommit.Error ?? "Unable to verify the locked Git commit.",
                verifiedCommit.ErrorKind
            );
        }
        resolvedCommit = canonicalCommit.ResolvedCommit;

        if (
            projectDirectory is not null
            && TryReuseCachedCommitCatalog(
                projectDirectory,
                source,
                sourceOrder,
                resolvedCommit,
                effectiveResourceLimits,
                cancellationToken
            )
                is { } cachedCatalog
        )
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(cachedCatalog);
        }

        var discovered = await DiscoverAsync(
            source,
            resolvedCommit,
            effectiveResourceLimits,
            transportMode,
            cancellationToken
        );
        return discovered.Value is { } packs
            ? ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(
                CreateCatalog(source, sourceOrder, resolvedCommit, packs)
            )
            : ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                discovered.Error ?? "Unable to discover locked Git packs.",
                discovered.ErrorKind
            );
    }

    public ManifestOperationResult<IReadOnlyList<CatalogPack>> BrowseCached(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        ResourceLimits? resourceLimits = null
    )
    {
        var cacheSession = GitSourceCacheSession.Open(
            fileSystem,
            cache,
            projectDirectory,
            source,
            resourceLimits
        );
        if (cacheSession.Value is not { } session)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                cacheSession.Error ?? "Unable to prepare the Git source cache."
            );
        }
        using var cacheSessionScope = session;

        var loadedCache = cache.Load(projectDirectory, source, resourceLimits);
        return loadedCache.Value is { } entry
            ? ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(
                CreateCatalog(source, sourceOrder, entry.ResolvedCommit, entry.Packs)
            )
            : ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success([]);
    }

    private async Task<ManifestOperationResult<List<GitCachedPack>>> DiscoverAsync(
        ProjectConfiguration.GitSource source,
        string resolvedCommit,
        ResourceLimits resourceLimits,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        console.SourceProgress.SetPhase(SourcePhase.FetchGitContent);
        LunapackTemporaryWorkspace? workspace = null;
        var timeout = TimeSpan.FromSeconds(source.TimeoutSeconds ?? DefaultTimeoutSeconds);
        try
        {
            workspace = LunapackTemporaryWorkspace.Create(
                fileSystem,
                CacheLocationKind.GitDiscovery,
                cleanupPath => GitTemporaryWorkspace.Delete(fileSystem, cleanupPath),
                cancellationToken
            );
            var workspacePath = workspace.Path;
            var preparationFailure = await PrepareWorkspaceAsync(
                source,
                resolvedCommit,
                workspacePath,
                timeout,
                transportMode,
                cancellationToken
            );
            if (preparationFailure is not null)
            {
                return preparationFailure;
            }

            console.SourceProgress.SetPhase(SourcePhase.ListGitFiles);
            var listed = await ListRepositoryPathsAsync(
                source,
                resolvedCommit,
                workspacePath,
                timeout,
                resourceLimits,
                transportMode,
                cancellationToken
            );
            if (listed.Value is not { } paths)
            {
                return ManifestOperationResult<List<GitCachedPack>>.Failure(
                    GitSourceFailureFormatter.Format(
                        source.Name,
                        listed.Error,
                        "Unable to list Git repository paths."
                    )
                );
            }
            if (paths.StandardOutputTruncated)
            {
                return ManifestOperationResult<List<GitCachedPack>>.Failure(
                    "Git repository path output was truncated; discovery cannot continue safely."
                );
            }

            var repositoryPaths = ParseRepositoryPaths(paths);
            var packs = await DiscoverPacksAsync(
                source,
                resolvedCommit,
                workspacePath,
                timeout,
                repositoryPaths,
                resourceLimits,
                transportMode,
                cancellationToken
            );
            return packs;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<List<GitCachedPack>>.Failure(exception.Message);
        }
        finally
        {
            workspace?.Dispose();
        }
    }

    private async Task<ManifestOperationResult<List<GitCachedPack>>?> PrepareWorkspaceAsync(
        ProjectConfiguration.GitSource source,
        string resolvedCommit,
        string workspace,
        TimeSpan timeout,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        fileSystem.Directory.CreateDirectory(workspace);
        var commands = new[]
        {
            (new[] { "init", "--quiet", workspace }, GitTransportMode.SecureOnly, (string?)null),
            (
                ["-C", workspace, "remote", "add", "--", "origin", source.Url],
                GitTransportMode.SecureOnly,
                null
            ),
            (
                new[]
                {
                    "-C",
                    workspace,
                    "fetch",
                    "--depth=1",
                    "--filter=blob:none",
                    "origin",
                    resolvedCommit,
                },
                transportMode,
                source.Url
            ),
        };
        foreach (var (command, commandTransportMode, repositoryUrl) in commands)
        {
            var result = await processRunner.RunAsync(
                command,
                timeout,
                commandTransportMode,
                repositoryUrl,
                cancellationToken
            );
            if (!result.IsSuccess)
            {
                return ManifestOperationResult<List<GitCachedPack>>.Failure(
                    GitSourceFailureFormatter.Format(
                        source.Name,
                        result.Error,
                        "Unable to prepare the Git discovery workspace."
                    )
                );
            }
        }

        return null;
    }

    private Task<ManifestOperationResult<GitProcessOutput>> ListRepositoryPathsAsync(
        ProjectConfiguration.GitSource source,
        string resolvedCommit,
        string workspace,
        TimeSpan timeout,
        ResourceLimits resourceLimits,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    ) =>
        processRunner.RunBoundedRecordsAsync(
            ["-C", workspace, "ls-tree", "-r", "-z", resolvedCommit, "--", source.Path ?? "."],
            timeout,
            resourceLimits.FilesPerGraph,
            "Git pack manifest enumeration",
            0,
            MaximumEnumerationOutputBytes,
            MaximumEnumerationRecordBytes,
            transportMode,
            source.Url,
            cancellationToken
        );

    private static List<RepositoryEntry> ParseRepositoryPaths(GitProcessOutput paths)
    {
        var entries = new List<RepositoryEntry>();
        foreach (
            var record in paths.StandardOutput.Split(
                '\0',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            // ls-tree records are "<mode> SP <type> SP <object> TAB <path>".
            var tab = record.IndexOf('\t', StringComparison.Ordinal);
            var header = tab < 0 ? [] : record[..tab].Split(' ');
            entries.Add(
                header.Length == 3
                    ? new RepositoryEntry(record[(tab + 1)..], header[1], header[2])
                    : new RepositoryEntry(record, null, null)
            );
        }

        return entries;
    }

    private sealed record RepositoryEntry(string Path, string? ObjectType, string? ObjectId);

    private async Task<ManifestOperationResult<List<GitCachedPack>>> DiscoverPacksAsync(
        ProjectConfiguration.GitSource source,
        string resolvedCommit,
        string workspace,
        TimeSpan timeout,
        IReadOnlyList<RepositoryEntry> repositoryEntries,
        ResourceLimits resourceLimits,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        var manifestEntries = repositoryEntries.Where(entry => IsManifestPath(entry.Path)).ToList();
        if (manifestEntries.Count is 0)
        {
            return ManifestOperationResult<List<GitCachedPack>>.Success([]);
        }

        if (
            manifestEntries.FirstOrDefault(entry =>
                !string.Equals(entry.ObjectType, "blob", StringComparison.Ordinal)
                || entry.ObjectId is null
                || !IsObjectId(entry.ObjectId)
            ) is
            { } unreadable
        )
        {
            return ManifestOperationResult<List<GitCachedPack>>.Failure(
                $"Unable to read Git source manifest '{unreadable.Path}' from '{source.Name}'."
            );
        }

        var objectIds = string.Join('\n', manifestEntries.Select(entry => entry.ObjectId)) + "\n";
        console.SourceProgress.SetPhase(SourcePhase.FetchGitContent);
        await PrefetchManifestBlobsAsync(
            source,
            workspace,
            timeout,
            objectIds,
            transportMode,
            cancellationToken
        );
        var contents = await ReadManifestBlobsAsync(
            source,
            workspace,
            timeout,
            objectIds,
            manifestEntries,
            resourceLimits,
            transportMode,
            cancellationToken
        );
        if (contents.Value is not { } manifestContents)
        {
            return ManifestOperationResult<List<GitCachedPack>>.Failure(
                contents.Error ?? "Unable to read Git source manifests.",
                contents.ErrorKind
            );
        }

        return await ParseManifestsAsync(
            source,
            repositoryEntries,
            manifestEntries,
            manifestContents
        );
    }

    private async Task<ManifestOperationResult<List<GitCachedPack>>> ParseManifestsAsync(
        ProjectConfiguration.GitSource source,
        IReadOnlyList<RepositoryEntry> repositoryEntries,
        List<RepositoryEntry> manifestEntries,
        List<string> manifestContents
    )
    {
        console.SourceProgress.SetPhase(
            SourcePhase.ValidateGitContent,
            total: manifestEntries.Count
        );
        var packs = new List<GitCachedPack>(manifestEntries.Count);
        var repositoryPaths = repositoryEntries.Select(entry => entry.Path).ToList();
        repositoryPaths.Sort(StringComparer.Ordinal);
        long catalogManifestBytes = 0;
        for (var index = 0; index < manifestEntries.Count; index++)
        {
            var path = manifestEntries[index].Path;
            var packPath = GetPackPath(path);
            var manifest = await TryParseAsync(
                manifestContents[index],
                GetPackSourceFiles(repositoryPaths, packPath)
            );
            if (manifest is null)
            {
                console.Debug(
                    $"Ignoring invalid pack manifest '{path}' from Git source '{source.Name}'."
                );
            }
            else
            {
                catalogManifestBytes = checked(catalogManifestBytes + manifest.ManifestByteCount);
                if (catalogManifestBytes > CatalogManifestBudget.MaximumManifestBytes)
                {
                    return ManifestOperationResult<List<GitCachedPack>>.Failure(
                        $"Git pack catalog manifest content exceeds its {CatalogManifestBudget.MaximumManifestBytes} byte limit (at least {catalogManifestBytes} bytes observed).",
                        ManifestOperationErrorKind.ResourceLimitExceeded
                    );
                }
                packs.Add(manifest with { PackPath = packPath });
            }
            console.SourceProgress.SetCompleted(index + 1);
        }

        return ManifestOperationResult<List<GitCachedPack>>.Success(packs);
    }

    /// <summary>
    /// Fetches every manifest blob in one request. The discovery workspace is a blobless
    /// partial clone, so reading manifests one by one would trigger one lazy fetch (a full
    /// network round trip) per manifest. Failure is not fatal: the subsequent read falls back
    /// to Git's lazy fetch for any blob that is still missing.
    /// </summary>
    private async Task PrefetchManifestBlobsAsync(
        ProjectConfiguration.GitSource source,
        string workspace,
        TimeSpan timeout,
        string objectIds,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        var prefetch = await processRunner.RunBinaryAsync(
            [
                "-C",
                workspace,
                "fetch",
                "--quiet",
                "--no-tags",
                "--no-write-fetch-head",
                "--recurse-submodules=no",
                "--filter=blob:none",
                "--stdin",
                "origin",
            ],
            objectIds,
            timeout,
            MaximumPrefetchOutputBytes,
            "Git pack manifest prefetch",
            transportMode,
            source.Url,
            cancellationToken
        );
        if (!prefetch.IsSuccess)
        {
            console.Debug(
                $"Batch manifest prefetch for Git source '{source.Name}' failed; reading manifests individually. {prefetch.Error}"
            );
        }
    }

    private async Task<ManifestOperationResult<List<string>>> ReadManifestBlobsAsync(
        ProjectConfiguration.GitSource source,
        string workspace,
        TimeSpan timeout,
        string objectIds,
        IReadOnlyList<RepositoryEntry> manifestEntries,
        ResourceLimits resourceLimits,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        // The in-memory batch includes protocol headers as well as content. Cap the raw capture
        // at the catalog-wide content budget instead of multiplying a per-manifest limit by an
        // attacker-controlled record count; ParseBatchOutput still reports per-record and
        // aggregate content-limit failures separately.
        var outputLimit = CatalogManifestBudget.MaximumManifestBytes;
        var read = await processRunner.RunBinaryAsync(
            ["-C", workspace, "cat-file", "--batch"],
            objectIds,
            timeout,
            outputLimit,
            "Git pack manifests",
            transportMode,
            source.Url,
            cancellationToken
        );
        if (read.Value is not { } output)
        {
            return ManifestOperationResult<List<string>>.Failure(
                GitSourceFailureFormatter.Format(
                    source.Name,
                    read.Error,
                    $"Unable to read Git source manifests from '{source.Name}'."
                ),
                read.ErrorKind
            );
        }

        return ParseBatchOutput(output, manifestEntries, resourceLimits.PackManifestBytes);
    }

    /// <summary>
    /// Parses <c>git cat-file --batch</c> output: for each requested object a
    /// "&lt;oid&gt; SP &lt;type&gt; SP &lt;size&gt; LF" header, the raw content, then LF.
    /// </summary>
    private static ManifestOperationResult<List<string>> ParseBatchOutput(
        byte[] output,
        IReadOnlyList<RepositoryEntry> manifestEntries,
        long manifestByteLimit
    )
    {
        var contents = new List<string>(manifestEntries.Count);
        var position = 0;
        long aggregateManifestBytes = 0;
        foreach (var entry in manifestEntries)
        {
            var headerEnd = Array.IndexOf(output, (byte)'\n', position);
            if (headerEnd < 0)
            {
                return UnreadableManifest(entry.Path);
            }

            var header = System
                .Text.Encoding.ASCII.GetString(output, position, headerEnd - position)
                .Split(' ');
            if (
                header.Length != 3
                || !string.Equals(header[0], entry.ObjectId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(header[1], "blob", StringComparison.Ordinal)
                || !long.TryParse(
                    header[2],
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var size
                )
            )
            {
                return UnreadableManifest(entry.Path);
            }
            if (size > manifestByteLimit)
            {
                return ManifestOperationResult<List<string>>.Failure(
                    $"Git pack manifest '{entry.Path}' exceeds its {manifestByteLimit} byte limit (at least {size} bytes read).",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }
            if (size > CatalogManifestBudget.MaximumManifestBytes - aggregateManifestBytes)
            {
                var observedBytes =
                    aggregateManifestBytes > long.MaxValue - size
                        ? long.MaxValue
                        : aggregateManifestBytes + size;
                return ManifestOperationResult<List<string>>.Failure(
                    $"Git pack catalog manifests exceed the {CatalogManifestBudget.MaximumManifestBytes} byte aggregate limit (at least {observedBytes} bytes read).",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }
            aggregateManifestBytes += size;

            var contentStart = headerEnd + 1;
            if (size > output.Length - contentStart - 1 || output[contentStart + size] != '\n')
            {
                return UnreadableManifest(entry.Path);
            }

            var content = new ReadOnlySpan<byte>(output, contentStart, (int)size);
            if (content.StartsWith(Utf8ByteOrderMark))
            {
                content = content[Utf8ByteOrderMark.Length..];
            }
            contents.Add(_manifestEncoding.GetString(content));
            position = contentStart + (int)size + 1;
        }

        return ManifestOperationResult<List<string>>.Success(contents);
    }

    private static ManifestOperationResult<List<string>> UnreadableManifest(string path) =>
        ManifestOperationResult<List<string>>.Failure(
            $"Git source manifest '{path}' could not be read from the batch output."
        );

    private static bool IsObjectId(string value) =>
        value.Length is 40 or 64 && value.All(char.IsAsciiHexDigit);

    private static List<CatalogPack> CreateCatalog(
        ProjectConfiguration.GitSource source,
        int sourceOrder,
        string resolvedCommit,
        IReadOnlyList<GitCachedPack> packs
    ) =>
        [
            .. packs.Select(pack =>
            {
                if (!NuGetVersion.TryParse(pack.Version, out var version))
                {
                    throw new InvalidOperationException(
                        $"Git pack '{pack.Id}' has an invalid cached version '{pack.Version}'."
                    );
                }

                return new CatalogPack(
                    source.Url,
                    pack.PackPath,
                    sourceOrder,
                    pack.Manifest,
                    version,
                    source.Name,
                    ConfiguredSourceIdentity.Create(source),
                    new GitSourceProvenance
                    {
                        Url = source.Url,
                        Ref = source.Ref,
                        Path = source.Path,
                        ResolvedCommit = resolvedCommit,
                    },
                    pack.PackPath,
                    ManifestByteCount: pack.ManifestByteCount
                );
            }),
        ];

    private static async Task<GitCachedPack?> TryParseAsync(
        string contents,
        IReadOnlyCollection<string> sourceFiles
    )
    {
        try
        {
            var manifest = _deserializer.Deserialize<PackManifest>(contents);
            if (
                manifest is null
                || !NuGetVersion.TryParse(manifest.Version, out _)
                || PackManifestYamlValidator.Validate(contents) is not null
            )
            {
                return null;
            }

            manifest = PackManifestPathNormalizer.Normalize(manifest);

            return (await PackManifestValidator.ValidateAsync(manifest, sourceFiles)).Count is 0
                ? new GitCachedPack
                {
                    Id = manifest.Id,
                    Version = manifest.Version,
                    Manifest = manifest,
                    ManifestByteCount = System.Text.Encoding.UTF8.GetByteCount(contents),
                    PackPath = string.Empty,
                }
                : null;
        }
        catch (YamlDotNet.Core.YamlException)
        {
            return null;
        }
    }

    private static string GetPackPath(string manifestPath)
    {
        var separator = manifestPath.LastIndexOf('/');
        return separator < 0 ? "." : manifestPath[..separator];
    }

    private static List<string> GetPackSourceFiles(List<string> repositoryPaths, string packPath)
    {
        if (string.Equals(packPath, ".", StringComparison.Ordinal))
        {
            return repositoryPaths;
        }

        var prefix = $"{packPath}/";
        var first = repositoryPaths.BinarySearch(prefix, StringComparer.Ordinal);
        var files = new List<string>();
        for (var index = first < 0 ? ~first : first; index < repositoryPaths.Count; index++)
        {
            var path = repositoryPaths[index];
            if (!path.StartsWith(prefix, StringComparison.Ordinal))
            {
                break;
            }
            files.Add(path[prefix.Length..]);
        }
        return files;
    }

    private static bool IsManifestPath(string path) =>
        string.Equals(path, "pack.yml", StringComparison.Ordinal)
        || path.EndsWith("/pack.yml", StringComparison.Ordinal);

    private static bool IsSafeRepositoryPath(string? path) =>
        path is null
        || (
            !Path.IsPathRooted(path)
            && path.Split(['/', '\\'])
                .All(segment => !string.Equals(segment, "..", StringComparison.Ordinal))
        );
}
