using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Sources;
using NuGet.Versioning;

namespace Lunapack.Cli.Catalog;

/// <summary>
/// Looks up renamed releases in a catalog. A redirect applies to one version within one source.
/// </summary>
internal sealed class PackRedirectIndex
{
    internal const int MaximumChainLength = 16;

    private readonly IReadOnlyList<CatalogPack> _catalog;
    private readonly Dictionary<ReleaseKey, List<CatalogPack>> _claims = [];

    /// <param name="includeDrafts">
    /// Whether draft packs redirect earlier IDs. A draft is not released, so its rename has no effect
    /// on consumers. An OCI redirect is always published deliberately.
    /// </param>
    public PackRedirectIndex(IReadOnlyList<CatalogPack> catalog, bool includeDrafts = false)
    {
        _catalog = catalog;
        foreach (var pack in catalog)
        {
            if (pack.Manifest.Draft && !includeDrafts && pack.OciSource is null)
            {
                continue;
            }

            foreach (var replacedId in pack.EffectiveReplaces)
            {
                var key = new ReleaseKey(pack.SourceIdentity, replacedId, CreateVersionKey(pack));
                if (!_claims.TryGetValue(key, out var claimants))
                {
                    _claims[key] = claimants = [];
                }

                var isKnown = claimants.Exists(claimant =>
                    string.Equals(claimant.Manifest.Id, pack.Manifest.Id, StringComparison.Ordinal)
                );
                if (!isKnown)
                {
                    claimants.Add(pack);
                }
            }
        }
    }

    public static IReadOnlyList<CatalogPack> ExcludeReplaced(
        IReadOnlyList<CatalogPack> catalog,
        bool includeDrafts = false
    )
    {
        var index = new PackRedirectIndex(catalog, includeDrafts);
        if (index._claims.Count == 0)
        {
            return catalog;
        }

        // An OCI pack is found in its own repository and again through each redirect to it.
        return
        [
            .. catalog
                .Where(pack => !index.IsReplaced(pack))
                .GroupBy(pack =>
                    (
                        pack.SourceIdentity,
                        pack.SourceOrder,
                        pack.Manifest.Id,
                        pack.Version,
                        pack.PackDirectory
                    )
                )
                .Select(MergeConfirmedReplaces),
        ];
    }

    private static CatalogPack MergeConfirmedReplaces(IEnumerable<CatalogPack> duplicates)
    {
        var packs = duplicates.ToList();
        return packs.Count == 1
            ? packs[0]
            : packs[0] with
            {
                ConfirmedReplaces =
                [
                    .. packs
                        .SelectMany(pack => pack.ConfirmedReplaces)
                        .Distinct(StringComparer.Ordinal),
                ],
            };
    }

    public bool IsReplaced(CatalogPack pack) =>
        _claims.ContainsKey(
            new ReleaseKey(pack.SourceIdentity, pack.Manifest.Id, CreateVersionKey(pack))
        );

    /// <summary>Follows the redirect of an exact release to the last pack in its chain.</summary>
    public ManifestOperationResult<CatalogPack?> Find(
        ConfiguredSourceIdentity source,
        string packId,
        NuGetVersion version
    )
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { packId };
        CatalogPack? target = null;
        var currentId = packId;
        while (true)
        {
            var next = FindNext(source, currentId, version);
            if (!next.IsSuccess)
            {
                return next;
            }

            if (next.Value is not { } pack)
            {
                return ManifestOperationResult<CatalogPack?>.Success(target);
            }

            if (!visited.Add(pack.Manifest.Id))
            {
                return ManifestOperationResult<CatalogPack?>.Failure(
                    $"Pack rename for '{packId}@{version.ToNormalizedString()}' contains a cycle at '{pack.Manifest.Id}'."
                );
            }

            if (visited.Count > MaximumChainLength + 1)
            {
                return ManifestOperationResult<CatalogPack?>.Failure(
                    $"Pack rename for '{packId}@{version.ToNormalizedString()}' exceeds its {MaximumChainLength} step limit."
                );
            }

            target = pack;
            currentId = pack.Manifest.Id;
        }
    }

    /// <summary>
    /// Selects the release a request refers to and returns its redirect target, or
    /// <see langword="null"/> when that release was not renamed.
    /// </summary>
    public ManifestOperationResult<PackRedirectTarget?> FindForRequest(
        string packId,
        string? requestedVersion,
        ConfiguredSourceIdentity? source,
        bool directlyInstallableOnly
    )
    {
        NuGetVersion? exactVersion = null;
        if (
            requestedVersion is not null
            && !NuGetVersion.TryParse(requestedVersion, out exactVersion)
        )
        {
            return ManifestOperationResult<PackRedirectTarget?>.Success(null);
        }

        var renamedReleases = _claims
            .Where(claim => string.Equals(claim.Key.Id, packId, StringComparison.Ordinal))
            .Select(claim => new Release(claim.Value[0], IsRenamed: true));
        var currentReleases = _catalog
            .Where(pack =>
                string.Equals(pack.Manifest.Id, packId, StringComparison.Ordinal)
                && !IsReplaced(pack)
                && (!directlyInstallableOnly || pack.Manifest.DirectInstallable)
            )
            .Select(pack => new Release(pack, IsRenamed: false));
        var selected = renamedReleases
            .Concat(currentReleases)
            .Where(release =>
                (source is null || release.Pack.SourceIdentity == source)
                && (
                    exactVersion is null
                    || VersionComparer.VersionRelease.Compare(release.Pack.Version, exactVersion)
                        == 0
                )
            )
            .OrderByDescending(release => release.Pack.Version, VersionComparer.VersionRelease)
            .ThenBy(release => release.Pack.SourceOrder)
            .FirstOrDefault();
        if (selected is not { IsRenamed: true })
        {
            return ManifestOperationResult<PackRedirectTarget?>.Success(null);
        }

        var version = selected.Pack.Version;
        var target = Find(selected.Pack.SourceIdentity, packId, version);
        return target.Value is { } pack
            ? ManifestOperationResult<PackRedirectTarget?>.Success(
                new PackRedirectTarget(pack, CreateRename(packId, pack))
            )
            : ManifestOperationResult<PackRedirectTarget?>.Failure(
                target.Error ?? $"Unable to follow the rename of pack '{packId}'."
            );
    }

    /// <summary>Finds the redirect for an installed release within its locked source.</summary>
    public ManifestOperationResult<PackRedirectTarget?> FindForInstalled(
        ConfiguredSourceIdentity source,
        PackRedirectRequest request
    )
    {
        if (!NuGetVersion.TryParse(request.Version, out var version))
        {
            return ManifestOperationResult<PackRedirectTarget?>.Success(null);
        }

        var target = Find(source, request.Id, version);
        if (!target.IsSuccess)
        {
            return ManifestOperationResult<PackRedirectTarget?>.Failure(target.Error!);
        }

        if (target.Value is not { } pack)
        {
            return ManifestOperationResult<PackRedirectTarget?>.Success(null);
        }

        // An incomplete rename leaves newer releases under the old ID. A floating pack follows those.
        var hasNewerCurrentRelease =
            request.IsFloating
            && _catalog.Any(candidate =>
                string.Equals(candidate.Manifest.Id, request.Id, StringComparison.Ordinal)
                && candidate.SourceIdentity == source
                && candidate.Manifest.DirectInstallable
                && !IsReplaced(candidate)
                && VersionComparer.VersionRelease.Compare(candidate.Version, version) > 0
            )
            && !IsLatestReleaseRenamed(source, request.Id);
        return ManifestOperationResult<PackRedirectTarget?>.Success(
            hasNewerCurrentRelease
                ? null
                : new PackRedirectTarget(pack, CreateRename(request.Id, pack))
        );
    }

    /// <summary>
    /// Explains why an installed release that was not renamed cannot be updated, because the latest
    /// version of its ID was. Returns null when the installed release can stay on its ID.
    /// </summary>
    public string? DescribeUncoveredInstall(
        ConfiguredSourceIdentity? source,
        string packId,
        string version
    ) =>
        IsLatestReleaseRenamed(source, packId)
            ? DescribeUncoveredVersion(packId, version, source)
            : null;

    /// <summary>Compares only releases that a requested pack can select.</summary>
    private bool IsLatestReleaseRenamed(ConfiguredSourceIdentity? source, string packId)
    {
        var latestRenamed = _claims
            .Where(claim =>
                string.Equals(claim.Key.Id, packId, StringComparison.Ordinal)
                && (source is null || claim.Key.Source == source)
                && claim.Value.Exists(pack => pack.Manifest.DirectInstallable)
            )
            .Select(claim => claim.Value[0].Version)
            .Max(VersionComparer.VersionRelease);
        return latestRenamed is not null
            && !_catalog.Any(pack =>
                string.Equals(pack.Manifest.Id, packId, StringComparison.Ordinal)
                && (source is null || pack.SourceIdentity == source)
                && pack.Manifest.DirectInstallable
                && !IsReplaced(pack)
                && VersionComparer.VersionRelease.Compare(pack.Version, latestRenamed) > 0
            );
    }

    /// <summary>Explains a rename that exists for the ID, but not for the requested version.</summary>
    /// <param name="source">The only source to consider, or null for a request without a source.</param>
    public string? DescribeUncoveredVersion(
        string packId,
        string version,
        ConfiguredSourceIdentity? source
    )
    {
        var claimants = _claims
            .Where(claim =>
                string.Equals(claim.Key.Id, packId, StringComparison.Ordinal)
                && (source is null || claim.Key.Source == source)
            )
            .SelectMany(claim => claim.Value)
            .OrderBy(pack => pack.Version, VersionComparer.VersionRelease)
            .Select(pack => $"'{pack.Manifest.Id}@{pack.Manifest.Version}'")
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return claimants.Count == 0
            ? null
            : $"Pack '{packId}' was renamed, but version '{version}' has no renamed release. Only {string.Join(", ", claimants)} replaces it, and a rename applies to the same version only.";
    }

    private ManifestOperationResult<CatalogPack?> FindNext(
        ConfiguredSourceIdentity source,
        string packId,
        NuGetVersion version
    )
    {
        var versionKey = CreateVersionKey(version);
        if (!_claims.TryGetValue(new ReleaseKey(source, packId, versionKey), out var claimants))
        {
            return ManifestOperationResult<CatalogPack?>.Success(null);
        }

        if (claimants.Count == 1)
        {
            return ManifestOperationResult<CatalogPack?>.Success(claimants[0]);
        }

        // After a second rename the last pack lists every earlier ID, so skip claimants that were
        // themselves replaced by another claimant.
        var current = claimants
            .Where(claimant =>
                !claimants.Exists(other =>
                    !ReferenceEquals(other, claimant)
                    && other.EffectiveReplaces.Contains(
                        claimant.Manifest.Id,
                        StringComparer.Ordinal
                    )
                )
            )
            .ToList();
        if (current.Count == 1)
        {
            return ManifestOperationResult<CatalogPack?>.Success(current[0]);
        }

        var names = string.Join(
            ", ",
            claimants.Select(claimant => $"'{claimant.Manifest.Id}'").Order(StringComparer.Ordinal)
        );
        return ManifestOperationResult<CatalogPack?>.Failure(
            $"Several packs replace '{packId}@{version.ToNormalizedString()}' in source '{claimants[0].SourceName}': {names}. Exactly one pack may replace a release."
        );
    }

    private static PackRename CreateRename(string oldId, CatalogPack target) =>
        new(
            oldId,
            target.Manifest.Id,
            target.Manifest.Version,
            target.SourceName,
            target.SourceIdentity
        );

    private static string CreateVersionKey(CatalogPack pack) => CreateVersionKey(pack.Version);

    private static string CreateVersionKey(NuGetVersion version) =>
        version.ToNormalizedString().ToUpperInvariant();

    private readonly record struct ReleaseKey(
        ConfiguredSourceIdentity Source,
        string Id,
        string Version
    );

    private sealed record Release(CatalogPack Pack, bool IsRenamed);
}
