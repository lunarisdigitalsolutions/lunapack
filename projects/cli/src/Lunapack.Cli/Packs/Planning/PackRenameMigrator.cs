using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using NuGet.Versioning;

namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// Applies pack renames to loaded project state, so planning treats a renamed pack as the same pack.
/// The result is only written when the calling command saves it.
/// </summary>
internal sealed class PackRenameMigrator(PackCatalog packCatalog, CliConsole console)
{
    /// <param name="requireRegistryChecks">
    /// Whether a failed OCI redirect check is an error. Commands that select releases need this so a
    /// registry problem cannot silently keep an earlier ID.
    /// </param>
    /// <param name="warnUnavailable">
    /// Whether to warn about unavailable sources. A command checks sources again while planning, so
    /// only one of its checks should warn.
    /// </param>
    /// <param name="requestedRoots">
    /// The roots a command is about to apply, or null to use the saved ones. They decide which packs
    /// follow newer releases of an earlier ID, so an explicit version is not treated as floating.
    /// </param>
    public async Task<ManifestOperationResult<ProjectState>> MigrateAsync(
        string projectDirectory,
        ProjectState state,
        bool requireRegistryChecks,
        bool warnUnavailable = true,
        IReadOnlyList<ProjectConfiguration.RequestedPack>? requestedRoots = null
    )
    {
        var targets = new List<PackRedirectTarget>();
        foreach (var source in state.Configuration.Sources)
        {
            if (source.Kind is ProjectSourceKind.Unknown)
            {
                continue;
            }

            var identity = ConfiguredSourceIdentity.Create(source);
            var requests = CreateRequests(
                state,
                identity,
                requestedRoots ?? state.Configuration.Packs
            );
            if (requests.Count == 0)
            {
                continue;
            }

            var redirects = await packCatalog.FindRedirectsAsync(
                projectDirectory,
                state.Configuration,
                source,
                requests,
                state.EffectiveResourceLimits
            );
            if (redirects.Value is { } sourceTargets)
            {
                targets.AddRange(sourceTargets);
                continue;
            }

            if (redirects.ErrorKind == ManifestOperationErrorKind.InvalidPackRename)
            {
                return ManifestOperationResult<ProjectState>.Failure(
                    redirects.Error!,
                    redirects.ErrorKind
                );
            }

            var error =
                $"Unable to check source '{source.Name}' for renamed packs: {redirects.Error ?? "source unavailable"}";
            if (requireRegistryChecks && source.Kind is ProjectSourceKind.Oci)
            {
                return ManifestOperationResult<ProjectState>.Failure(error, redirects.ErrorKind);
            }

            if (warnUnavailable)
            {
                console.Warning(error);
            }
        }

        return targets.Count == 0
            ? ManifestOperationResult<ProjectState>.Success(state)
            : Apply(state, targets);
    }

    /// <summary>Adds renames found while resolving packs that were not installed before.</summary>
    public static ProjectState AddRenames(ProjectState state, IReadOnlyList<PackRename> renames)
    {
        var added = renames.Except(state.Renames).ToList();
        return added.Count == 0
            ? state
            : state with
            {
                BeforeRenames = state.BeforeRenames ?? state,
                Renames = [.. state.Renames, .. added],
            };
    }

    public static ProjectConfiguration RewriteTrust(
        ProjectConfiguration configuration,
        IReadOnlyList<PackRename> renames
    )
    {
        var trustedPacks = configuration
            .Trust.Packs.Select(pack =>
                renames.FirstOrDefault(rename =>
                    string.Equals(rename.OldId, pack.Id, StringComparison.Ordinal)
                    && string.Equals(rename.SourceName, pack.Source, StringComparison.Ordinal)
                )
                    is { } rename
                    ? pack with
                    {
                        Id = rename.NewId,
                    }
                    : pack
            )
            .Distinct()
            .ToList();
        return trustedPacks.SequenceEqual(configuration.Trust.Packs)
            ? configuration
            : configuration with
            {
                Trust = configuration.Trust with { Packs = trustedPacks },
            };
    }

    /// <summary>
    /// Finds a rename that a new release would bring in for a pack that stays installed under its
    /// earlier ID. Applying it would remove one pack and install another.
    /// </summary>
    public static string? FindUncoveredInstall(ProjectState state, IEnumerable<PackRename> renames)
    {
        foreach (var rename in renames)
        {
            var installed = state.LockFile.Packs.Find(pack =>
                string.Equals(pack.Id, rename.OldId, StringComparison.Ordinal)
            );
            if (installed is not null)
            {
                return $"Pack '{rename.OldId}' was renamed to '{rename.NewId}', but the installed version '{installed.Version}' cannot move to version '{rename.Version}'. A rename applies to the same version only, and the latest version of a pack must be renamed too.";
            }
        }

        return null;
    }

    public static string? FindLinkCollision(ProjectState state, IEnumerable<PackRename> renames)
    {
        var collision = renames.FirstOrDefault(rename =>
            state.Configuration.Links.ContainsKey(rename.NewId)
            || state.LockFile.Links.ContainsKey(rename.NewId)
        );
        return collision is null
            ? null
            : $"Pack '{collision.OldId}' was renamed to '{collision.NewId}', but a link already uses that name. Rename the link first.";
    }

    /// <summary>
    /// Replaces an earlier ID. A reference to another version stays unchanged, because a rename
    /// applies to one version only.
    /// </summary>
    public static PackReference Translate(
        PackReference reference,
        IReadOnlyList<PackRename> renames
    )
    {
        var rename = renames.FirstOrDefault(rename =>
            string.Equals(rename.OldId, reference.Id, StringComparison.Ordinal)
            && (reference.Version is null || IsSameVersion(rename.Version, reference.Version))
        );
        return rename is null ? reference : new PackReference(rename.NewId, reference.Version);
    }

    /// <summary>
    /// Replaces an earlier ID after resolution. An unversioned reference stays unchanged when the
    /// graph still contains its ID, because then only another version was renamed.
    /// </summary>
    public static PackReference Translate(PackReference reference, ResolvedPackGraph graph) =>
        Translate(reference, graph, graph.Renames);

    public static PackReference Translate(
        PackReference reference,
        ResolvedPackGraph graph,
        IReadOnlyList<PackRename> renames
    ) =>
        reference.Version is null
        && graph.Packs.Any(pack =>
            string.Equals(pack.Manifest.Id, reference.Id, StringComparison.Ordinal)
        )
            ? reference
            : Translate(reference, renames);

    /// <summary>
    /// Finds the locked releases a pack had before the renames of this operation. Integrity checks
    /// need them, because a migrated lock entry already describes the new release.
    /// </summary>
    public static IEnumerable<ProjectLockFile.ResolvedPack> FindOriginalLockedPacks(
        ProjectState state,
        string packId
    ) =>
        (state.BeforeRenames ?? state).LockFile.Packs.Where(pack =>
            string.Equals(pack.Id, packId, StringComparison.Ordinal)
            || state.Renames.Any(rename =>
                string.Equals(rename.OldId, pack.Id, StringComparison.Ordinal)
                && string.Equals(rename.NewId, packId, StringComparison.Ordinal)
            )
        );

    private static bool IsSameVersion(string first, string second) =>
        NuGetVersion.TryParse(first, out var firstVersion)
        && NuGetVersion.TryParse(second, out var secondVersion)
        && VersionComparer.VersionRelease.Compare(firstVersion, secondVersion) == 0;

    public static List<ProjectConfiguration.RequestedPack> TranslateRoots(
        IReadOnlyList<ProjectConfiguration.RequestedPack> roots,
        ResolvedPackGraph graph
    ) =>
        [
            .. roots.Select(root =>
                root with
                {
                    Id = Translate(new PackReference(root.Id, root.Version), graph).Id,
                }
            ),
        ];

    private static List<PackRedirectRequest> CreateRequests(
        ProjectState state,
        ConfiguredSourceIdentity source,
        IReadOnlyList<ProjectConfiguration.RequestedPack> requestedRoots
    )
    {
        var dependencyIds = state
            .LockFile.Packs.SelectMany(pack => pack.Packs)
            .Select(reference => reference.Id)
            .ToHashSet(StringComparer.Ordinal);
        return
        [
            .. state
                .LockFile.Packs.Where(pack => pack.SourceIdentity == source)
                .Select(pack => new PackRedirectRequest(
                    pack.Id,
                    pack.Version,
                    IsFloating: !dependencyIds.Contains(pack.Id)
                        && requestedRoots.Any(root =>
                            string.Equals(root.Id, pack.Id, StringComparison.Ordinal)
                            && (root.Version is null || !IsSameVersion(root.Version, pack.Version))
                        )
                )),
        ];
    }

    private static ManifestOperationResult<ProjectState> Apply(
        ProjectState state,
        IReadOnlyList<PackRedirectTarget> targets
    )
    {
        var renames = targets.Select(target => target.Rename).ToList();
        if (FindLinkCollision(state, renames) is { } collision)
        {
            return ManifestOperationResult<ProjectState>.Failure(collision);
        }

        var targetsByOldId = targets.ToDictionary(
            target => target.Rename.OldId,
            StringComparer.Ordinal
        );
        var roots = MigrateRoots(state.Configuration.Packs, targetsByOldId);
        if (roots.Value is not { } requestedPacks)
        {
            return ManifestOperationResult<ProjectState>.Failure(roots.Error!);
        }

        var packs = MigrateLockedPacks(state.LockFile.Packs, targetsByOldId);
        if (packs.Value is not { } lockedPacks)
        {
            return ManifestOperationResult<ProjectState>.Failure(packs.Error!);
        }

        return ManifestOperationResult<ProjectState>.Success(
            state with
            {
                BeforeRenames = state.BeforeRenames ?? state,
                Configuration = RewriteTrust(
                    state.Configuration with
                    {
                        Packs = requestedPacks,
                    },
                    renames
                ),
                LockFile = state.LockFile with { Packs = lockedPacks },
                Renames = [.. state.Renames, .. renames],
            }
        );
    }

    private static ManifestOperationResult<List<ProjectConfiguration.RequestedPack>> MigrateRoots(
        List<ProjectConfiguration.RequestedPack> roots,
        Dictionary<string, PackRedirectTarget> targets
    )
    {
        var migrated = new List<ProjectConfiguration.RequestedPack>(roots.Count);
        var originalIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            var isRenamed = targets.TryGetValue(root.Id, out var target);
            if (isRenamed && !target!.Pack.Manifest.DirectInstallable)
            {
                return ManifestOperationResult<List<ProjectConfiguration.RequestedPack>>.Failure(
                    $"Pack '{root.Id}' was renamed to '{target.Rename.NewId}', which is not directly installable (directInstallable is false). Uninstall '{root.Id}' or keep using it only through another pack."
                );
            }

            var next = isRenamed ? root with { Id = target!.Rename.NewId } : root;
            var existing = migrated.Find(pack =>
                string.Equals(pack.Id, next.Id, StringComparison.Ordinal)
            );
            if (existing is null)
            {
                migrated.Add(next);
                originalIds[next.Id] = root.Id;
                continue;
            }

            var agrees =
                string.Equals(existing.Version, next.Version, StringComparison.Ordinal)
                && string.Equals(existing.Destination, next.Destination, StringComparison.Ordinal)
                && HaveSameMappings(existing.Remap?.Directories, next.Remap?.Directories)
                && HaveSameMappings(existing.Remap?.Files, next.Remap?.Files);
            if (!agrees)
            {
                return ManifestOperationResult<List<ProjectConfiguration.RequestedPack>>.Failure(
                    FormatConflict(originalIds[next.Id], root.Id, next.Id)
                );
            }
        }

        return ManifestOperationResult<List<ProjectConfiguration.RequestedPack>>.Success(migrated);
    }

    private static ManifestOperationResult<List<ProjectLockFile.ResolvedPack>> MigrateLockedPacks(
        List<ProjectLockFile.ResolvedPack> packs,
        Dictionary<string, PackRedirectTarget> targets
    )
    {
        var migrated = new List<ProjectLockFile.ResolvedPack>(packs.Count);
        var originalIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pack in packs)
        {
            var next = MigrateLockedPack(pack, targets);
            var existingIndex = migrated.FindIndex(candidate =>
                string.Equals(candidate.Id, next.Id, StringComparison.Ordinal)
            );
            if (existingIndex < 0)
            {
                migrated.Add(next);
                originalIds[next.Id] = pack.Id;
                continue;
            }

            var existing = migrated[existingIndex];
            var agrees =
                string.Equals(existing.Version, next.Version, StringComparison.Ordinal)
                && string.Equals(existing.Destination, next.Destination, StringComparison.Ordinal)
                && existing.SourceIdentity == next.SourceIdentity
                && HaveSameTargets(existing.ManagedFiles, next.ManagedFiles);
            if (!agrees)
            {
                return ManifestOperationResult<List<ProjectLockFile.ResolvedPack>>.Failure(
                    FormatConflict(originalIds[next.Id], pack.Id, next.Id)
                );
            }

            migrated[existingIndex] = MergeLockedPacks(existing, next);
        }

        return ManifestOperationResult<List<ProjectLockFile.ResolvedPack>>.Success(migrated);
    }

    private static ProjectLockFile.ResolvedPack MigrateLockedPack(
        ProjectLockFile.ResolvedPack pack,
        Dictionary<string, PackRedirectTarget> targets
    )
    {
        // Copy mutable entries, because the state before the migration is needed for rollback.
        var migrated = pack with
        {
            ManagedFiles = [.. pack.ManagedFiles.Select(file => file with { })],
            Packs =
            [
                .. pack
                    .Packs.Select(reference =>
                        targets.TryGetValue(reference.Id, out var dependency)
                            ? reference with
                            {
                                Id = dependency.Rename.NewId,
                                Version = dependency.Pack.Manifest.Version,
                            }
                            : reference with
                            { }
                    )
                    .Distinct(),
            ],
        };
        if (!targets.TryGetValue(pack.Id, out var target))
        {
            return migrated;
        }

        var release = target.Pack;
        return migrated with
        {
            Id = target.Rename.NewId,
            Version = release.Manifest.Version,
            GitSource = release.GitSource,
            OciSource = release.OciSource,
            PackPath =
                release.GitSource is not null ? release.RepositoryPath ?? "."
                : release.OciSource is not null ? "."
                : ProjectPath.Normalize(
                    Path.GetRelativePath(release.SourcePath, release.PackDirectory)
                ),
        };
    }

    private static ProjectLockFile.ResolvedPack MergeLockedPacks(
        ProjectLockFile.ResolvedPack existing,
        ProjectLockFile.ResolvedPack added
    ) =>
        existing with
        {
            ManagedFiles =
            [
                .. existing
                    .ManagedFiles.Concat(added.ManagedFiles)
                    .DistinctBy(GetDeclaredTarget, StringComparer.Ordinal),
            ],
            Packs = [.. existing.Packs.Concat(added.Packs).Distinct()],
            ExternalSources = existing
                .ExternalSources.Concat(added.ExternalSources)
                .DistinctBy(source => source.Key, StringComparer.Ordinal)
                .ToDictionary(source => source.Key, source => source.Value, StringComparer.Ordinal),
        };

    private static bool HaveSameTargets(
        IReadOnlyList<ProjectLockFile.ManagedFile> first,
        IReadOnlyList<ProjectLockFile.ManagedFile> second
    )
    {
        var targets = first
            .DistinctBy(GetDeclaredTarget, StringComparer.Ordinal)
            .ToDictionary(GetDeclaredTarget, file => file.TargetPath, StringComparer.Ordinal);
        return second.All(file =>
            !targets.TryGetValue(GetDeclaredTarget(file), out var target)
            || string.Equals(target, file.TargetPath, StringComparison.Ordinal)
        );
    }

    private static string GetDeclaredTarget(ProjectLockFile.ManagedFile file) =>
        file.DeclaredTargetPath ?? file.TargetPath;

    private static bool HaveSameMappings(
        Dictionary<string, string>? first,
        Dictionary<string, string>? second
    ) =>
        (first?.Count ?? 0) == (second?.Count ?? 0)
        && (
            first is null
            || first.All(mapping =>
                second!.TryGetValue(mapping.Key, out var target)
                && string.Equals(target, mapping.Value, StringComparison.Ordinal)
            )
        );

    private static string FormatConflict(string firstId, string secondId, string newId) =>
        $"Packs '{firstId}' and '{secondId}' are the same pack after a rename to '{newId}', but their version, source, destination or remaps differ. Uninstall one of them first.";
}
