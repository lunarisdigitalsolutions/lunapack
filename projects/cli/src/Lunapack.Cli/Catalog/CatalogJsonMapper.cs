using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Links;

namespace Lunapack.Cli.Catalog;

internal static class CatalogJsonMapper
{
    public static CliJsonDiscoverResult MapDiscover(IReadOnlyList<CatalogPack> packs) =>
        new([.. packs.Select(MapPack)]);

    public static CliJsonSearchResult MapSearch(
        string term,
        IReadOnlyList<CatalogPack> packs,
        IReadOnlyList<LinkSummary> links
    ) =>
        new(
            term,
            [.. packs.Select(MapPack)],
            [
                .. links
                    .OrderBy(link => link.Name, StringComparer.Ordinal)
                    .Select(link => new CliJsonSearchResult.MatchingLink(
                        link.Name,
                        link.Source,
                        link.Target,
                        link.Status
                    )),
            ]
        );

    private static CliJsonCatalogPack MapPack(CatalogPack pack) =>
        new(
            pack.Manifest.Id,
            pack.Manifest.Version,
            pack.Manifest.Name,
            pack.Manifest.Description,
            [.. pack.Manifest.Tags],
            pack.Manifest.Draft,
            pack.Manifest.Packs.Count > 0,
            pack.SourceName,
            pack.EffectiveReplaces is { Count: > 0 } replaces ? replaces : null
        );
}
