namespace Lunapack.Cli.Catalog.Commands;

/// <summary>
/// Explains how many packs the composite-only filter hid from a text catalog listing.
/// </summary>
internal static class CompositeFilterHint
{
    /// <summary>
    /// Returns the non-composite packs that the composite-only filter removes from browsing.
    /// </summary>
    public static IReadOnlyList<CatalogPack> SelectHiddenPacks(
        IReadOnlyList<CatalogPack> catalog,
        bool allowDraft
    ) =>
        [
            .. CatalogPackFilter
                .ForBrowsing(catalog, onlyComposites: false, allowDraft)
                .Where(pack =>
                    pack.Manifest.Packs.Count == 0 && (allowDraft || !pack.Manifest.Draft)
                ),
        ];

    /// <summary>
    /// Formats the hint, or returns <see langword="null"/> when no pack was hidden.
    /// </summary>
    public static string? Format(
        IEnumerable<CatalogPack> hiddenPacks,
        bool enabledByPreference,
        string preferenceKey
    )
    {
        var hiddenCount = hiddenPacks
            .Select(pack => pack.Manifest.Id)
            .Distinct(StringComparer.Ordinal)
            .Count();
        if (hiddenCount == 0)
        {
            return null;
        }

        var subject =
            hiddenCount == 1
                ? "1 non-composite pack was hidden"
                : $"{hiddenCount} non-composite packs were hidden";
        var remedy = enabledByPreference
            ? $"set '{preferenceKey}' to false with 'luna config set' to include them"
            : "run without '--only-composites' to include them";
        return $"{subject} because only composite packs are shown; {remedy}. Use '--show-all' for this invocation.";
    }
}
