using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using NuGet.Versioning;

namespace Lunapack.Cli.Packs.Validation;

/// <summary>Checks the <c>replaces</c> list of one release against the source that contains it.</summary>
internal sealed class PackRenameValidator(PackReleaseHistory releaseHistory)
{
    internal sealed record Result(IReadOnlyList<string> Issues, IReadOnlyList<string> Warnings);

    /// <param name="pack">The release that declares <c>replaces</c>.</param>
    /// <param name="sourceCatalog">All releases of the source that contains the pack.</param>
    /// <param name="localSourcePath">The source directory, or null for a remote source.</param>
    /// <param name="resourceLimits">The effective limits of the project.</param>
    public async Task<Result> ValidateAsync(
        CatalogPack pack,
        IReadOnlyList<CatalogPack> sourceCatalog,
        string? localSourcePath,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken = default
    )
    {
        var issues = new List<string>();
        var warnings = new List<string>();
        var index = new PackRedirectIndex(sourceCatalog, includeDrafts: true);
        foreach (var replacedId in pack.Manifest.Replaces ?? [])
        {
            if (pack.OciSource is not null)
            {
                AddMissingOciRedirect(pack, sourceCatalog, replacedId, warnings);
                continue;
            }

            var redirect = index.Find(pack.SourceIdentity, replacedId, pack.Version);
            if (!redirect.IsSuccess)
            {
                issues.Add(redirect.Error!);
                continue;
            }

            var releases = sourceCatalog
                .Where(release =>
                    string.Equals(release.Manifest.Id, replacedId, StringComparison.Ordinal)
                )
                .ToList();
            if (releases.Exists(release => HasVersion(release, pack.Version)))
            {
                issues.Add(
                    $"Source '{pack.SourceName}' still contains '{replacedId}@{pack.Manifest.Version}', which '{pack.Manifest.Id}@{pack.Manifest.Version}' replaces. Delete the earlier pack."
                );
            }
            else
            {
                await ValidateDeletedReleaseAsync(
                    pack,
                    replacedId,
                    releases,
                    localSourcePath,
                    resourceLimits,
                    issues,
                    warnings,
                    cancellationToken
                );
            }

            AddRemainingReleases(pack, replacedId, releases, index, warnings);
        }

        return new Result(issues, warnings);
    }

    private async Task ValidateDeletedReleaseAsync(
        CatalogPack pack,
        string replacedId,
        List<CatalogPack> releases,
        string? localSourcePath,
        ResourceLimits resourceLimits,
        List<string> issues,
        List<string> warnings,
        CancellationToken cancellationToken
    )
    {
        var history = localSourcePath is null
            ? PackReleaseHistory.Unavailable
            : await releaseHistory.FindVersionsAsync(
                localSourcePath,
                replacedId,
                resourceLimits.PackManifestBytes,
                cancellationToken
            );
        if (history.Versions.Any(version => IsVersion(version, pack.Version)))
        {
            return;
        }

        var knownVersions = releases
            .Select(release => release.Manifest.Version)
            .Concat(history.Versions)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (history.IsComplete && knownVersions.Count > 0)
        {
            issues.Add(
                $"Pack '{pack.Manifest.Id}@{pack.Manifest.Version}' replaces '{replacedId}', but '{replacedId}' never had version '{pack.Manifest.Version}'. Known versions: {string.Join(", ", knownVersions)}. Rename the pack at an existing version first."
            );
            return;
        }

        warnings.Add(
            $"Unable to verify that '{replacedId}@{pack.Manifest.Version}' existed. A rename applies to the same version only."
        );
    }

    private static void AddRemainingReleases(
        CatalogPack pack,
        string replacedId,
        List<CatalogPack> releases,
        PackRedirectIndex index,
        List<string> warnings
    )
    {
        var remaining = releases
            .Where(release => !index.IsReplaced(release))
            .OrderBy(release => release.Version, VersionComparer.VersionRelease)
            .Select(release => release.Manifest.Version)
            .ToList();
        if (remaining.Count > 0)
        {
            warnings.Add(
                $"These versions of '{replacedId}' are not renamed: {string.Join(", ", remaining)}. Add the same versions of '{pack.Manifest.Id}' with 'replaces' to redirect them."
            );
        }
    }

    private static void AddMissingOciRedirect(
        CatalogPack pack,
        IReadOnlyList<CatalogPack> sourceCatalog,
        string replacedId,
        List<string> warnings
    )
    {
        var isConfirmed = sourceCatalog.Any(release =>
            string.Equals(release.Manifest.Id, pack.Manifest.Id, StringComparison.Ordinal)
            && HasVersion(release, pack.Version)
            && release.EffectiveReplaces.Contains(replacedId, StringComparer.Ordinal)
        );
        if (!isConfirmed)
        {
            warnings.Add(
                $"Source '{pack.SourceName}' has no redirect from '{replacedId}@{pack.Manifest.Version}' to '{pack.Manifest.Id}@{pack.Manifest.Version}'. Publish the pack again to add it."
            );
        }
    }

    private static bool HasVersion(CatalogPack pack, NuGetVersion version) =>
        VersionComparer.VersionRelease.Compare(pack.Version, version) == 0;

    private static bool IsVersion(string value, NuGetVersion version) =>
        NuGetVersion.TryParse(value, out var parsed)
        && VersionComparer.VersionRelease.Compare(parsed, version) == 0;
}
