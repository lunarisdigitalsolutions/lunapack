using System.CommandLine;
using System.Diagnostics;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Links;
using Lunapack.Cli.Project;
using Spectre.Console;

namespace Lunapack.Cli.Catalog.Commands;

internal sealed class SearchPacksCommandHandler(
    CatalogService catalogService,
    CliPreferenceService preferenceService,
    LinkInspectionService linkInspectionService,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    NextStepAdvisor nextStepAdvisor,
    NextStepRenderer nextStepRenderer,
    WorkflowPrerequisiteGuard prerequisiteGuard,
    CliConsole console
)
{
    private const int DefaultVersionCount = 1;

    public Command CreateCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var searchTermArgument = new Argument<string>("term") { Description = "Pack search term." };
        var versionCountOption = new Option<int?>("--versions", "-v")
        {
            Description = "Maximum versions to display for each package.",
        };
        versionCountOption.CompletionSources.Add([
            .. Enumerable
                .Range(1, 10)
                .Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        ]);
        var allowDraftOption = new Option<bool>("--allow-draft")
        {
            Description = "Include draft packs.",
        };
        var onlyCompositesOption = new Option<bool>("--only-composites")
        {
            Description = "Show only composite packs.",
        };
        var showAllOption = new Option<bool>("--show-all")
        {
            Description =
                "Show both composite and non-composite packs. Use --allow-draft to include drafts.",
        };
        var formatOption = CliOutputFormatOption.Create();
        var command = new Command("search", "Search available packs.")
        {
            searchTermArgument,
            versionCountOption,
            allowDraftOption,
            onlyCompositesOption,
            showAllOption,
            formatOption,
        };
        command.SetAction(
            async (parseResult, cancellationToken) =>
            {
                if (
                    !CliOutputFormatOption.TryParse(
                        parseResult.GetValue(formatOption),
                        out var format
                    )
                )
                {
                    return console.Fail(
                        CliOutputFormatOption.FormatUnsupportedMessage(
                            parseResult.GetValue(formatOption)
                        )
                    );
                }

                var searchTerm = parseResult.GetValue(searchTermArgument);
                var versionCount = parseResult.GetValue(versionCountOption) ?? DefaultVersionCount;
                return await SearchAsync(
                    workspaceDirectoryResolver.Resolve(
                        projectDirectory,
                        parseResult.GetValue(workspaceOption)
                    ),
                    searchTerm ?? string.Empty,
                    versionCount,
                    parseResult.GetValue(allowDraftOption),
                    parseResult.GetValue(onlyCompositesOption),
                    format,
                    parseResult.InvocationConfiguration.Output,
                    showAll: parseResult.GetValue(showAllOption),
                    cancellationToken
                );
            }
        );

        return command;
    }

    public async Task<int> SearchAsync(
        string projectDirectory,
        string searchTerm,
        int versionCount,
        bool allowDraft = false,
        bool onlyComposites = false,
        CliOutputFormat format = CliOutputFormat.Text,
        TextWriter? output = null,
        bool showAll = false,
        CancellationToken cancellationToken = default
    )
    {
        var jsonOutput = format == CliOutputFormat.Json ? output ?? Console.Out : null;
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return Fail("Search term must not be empty.", jsonOutput);
        }

        if (versionCount is < 1 or > PackCatalog.MaximumVersionCount)
        {
            return Fail(
                $"The version limit must be between 1 and {PackCatalog.MaximumVersionCount}.",
                jsonOutput
            );
        }

        var prerequisiteFailure = await prerequisiteGuard.RequireSourcesAsync(projectDirectory);
        if (prerequisiteFailure is not null)
        {
            WriteJsonFailure(jsonOutput);
            return prerequisiteFailure.Value;
        }

        var startedAt = Stopwatch.GetTimestamp();
        var catalog = await catalogService.LoadAsync(projectDirectory, cancellationToken);
        if (catalog.Value is not { } catalogPacks)
        {
            return Fail(catalog.Error, jsonOutput);
        }

        var preferences = await preferenceService.ResolveAsync(projectDirectory);
        if (preferences.Value is not { } effectivePreferences)
        {
            return Fail(preferences.Error, jsonOutput);
        }

        var normalizedSearchTerm = searchTerm.Trim();
        var filterComposites =
            !showAll && (onlyComposites || effectivePreferences.SearchOnlyComposites);
        var packs = PackCatalog.Search(
            SelectSearchablePacks(catalogPacks, allowDraft, filterComposites),
            normalizedSearchTerm
        );
        var linkSummaries = await linkInspectionService.ListAsync(projectDirectory);
        if (linkSummaries.Value is not { } links)
        {
            return Fail(linkSummaries.Error, jsonOutput);
        }

        var matchingLinks = SearchLinks(links, normalizedSearchTerm);
        var releases = PackCatalog.GetRecentReleases(packs, versionCount);
        if (jsonOutput is not null)
        {
            CliJsonWriter.WriteSearch(
                jsonOutput,
                CatalogJsonMapper.MapSearch(normalizedSearchTerm, releases, matchingLinks)
            );
            return 0;
        }

        var hiddenPacksHint = filterComposites
            ? FormatHiddenPacksHint(
                catalogPacks,
                allowDraft,
                normalizedSearchTerm,
                effectivePreferences.SearchOnlyComposites
            )
            : null;
        if (packs.Count == 0 && matchingLinks.Count == 0)
        {
            WriteHint(hiddenPacksHint);
            return console.Fail($"No packs or links were found for '{normalizedSearchTerm}'.");
        }

        RenderResults(releases, matchingLinks, startedAt);
        WriteHint(hiddenPacksHint);
        nextStepRenderer.Render(nextStepAdvisor.Recommend(NextStepContext.PacksSearched));
        return 0;
    }

    private static string? FormatHiddenPacksHint(
        IReadOnlyList<CatalogPack> catalogPacks,
        bool allowDraft,
        string searchTerm,
        bool enabledByPreference
    ) =>
        CompositeFilterHint.Format(
            PackCatalog.Search(
                CompositeFilterHint.SelectHiddenPacks(catalogPacks, allowDraft),
                searchTerm
            ),
            enabledByPreference,
            "search.only-composites"
        );

    private void WriteHint(string? hint)
    {
        if (hint is not null)
        {
            console.Info(hint);
        }
    }

    private static List<CatalogPack> SelectSearchablePacks(
        IReadOnlyList<CatalogPack> catalogPacks,
        bool allowDraft,
        bool onlyComposites
    ) =>
        [
            .. CatalogPackFilter
                .ForBrowsing(catalogPacks, onlyComposites, allowDraft)
                .Where(pack => allowDraft || !pack.Manifest.Draft),
        ];

    private void RenderResults(
        IReadOnlyList<CatalogPack> releases,
        IReadOnlyList<LinkSummary> matchingLinks,
        long startedAt
    )
    {
        if (releases.Count > 0)
        {
            console.Render(CreatePackTable(releases));
        }

        if (matchingLinks.Count > 0)
        {
            console.Render(LinkOutputFormatter.CreateListTable(matchingLinks));
        }

        console.Info(
            $"Found {releases.Count} matching packs and {matchingLinks.Count} matching links ({CliDuration.Format(Stopwatch.GetElapsedTime(startedAt))})."
        );
    }

    private int Fail(string? message, TextWriter? jsonOutput)
    {
        var exitCode = console.Fail(message);
        WriteJsonFailure(jsonOutput);
        return exitCode;
    }

    private static void WriteJsonFailure(TextWriter? jsonOutput)
    {
        if (jsonOutput is not null)
        {
            CliJsonWriter.WriteSearch(jsonOutput, null);
        }
    }

    private static Table CreatePackTable(IReadOnlyList<CatalogPack> packs)
    {
        var table = new Table().Title("[bold]Search results[/]").Border(TableBorder.Rounded);
        table.AddColumn("[bold]Pack[/]");
        table.AddColumn("[bold]Version[/]");
        table.AddColumn("[bold]Description[/]");
        foreach (var pack in packs)
        {
            table.AddRow(
                Markup.Escape(
                    pack.EffectiveReplaces.Count == 0
                        ? pack.Manifest.Id
                        : $"{pack.Manifest.Id} (replaces {string.Join(", ", pack.EffectiveReplaces)})"
                ),
                Markup.Escape(pack.Manifest.Version),
                Markup.Escape(pack.Manifest.Description ?? "-")
            );
        }

        return table;
    }

    private static IReadOnlyList<LinkSummary> SearchLinks(
        IReadOnlyList<LinkSummary> links,
        string searchTerm
    ) =>
        [
            .. links.Where(link =>
                link.Name.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                || link.Source.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                || link.Target.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
            ),
        ];
}
