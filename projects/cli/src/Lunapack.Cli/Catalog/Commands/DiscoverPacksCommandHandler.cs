using System.CommandLine;
using System.Diagnostics;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Project;
using Spectre.Console;

namespace Lunapack.Cli.Catalog.Commands;

internal sealed class DiscoverPacksCommandHandler(
    CatalogService catalogService,
    CliPreferenceService preferenceService,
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
        var command = new Command("discover", "List available packs.")
        {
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

                return await DiscoverAsync(
                    workspaceDirectoryResolver.Resolve(
                        projectDirectory,
                        parseResult.GetValue(workspaceOption)
                    ),
                    parseResult.GetValue(versionCountOption) ?? DefaultVersionCount,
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

    public async Task<int> DiscoverAsync(
        string projectDirectory,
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

        var filterComposites =
            !showAll && (onlyComposites || effectivePreferences.DiscoverOnlyComposites);
        var eligiblePacks = CatalogPackFilter.ForBrowsing(
            catalogPacks,
            filterComposites,
            allowDraft
        );

        var packs = PackCatalog
            .GetRecentReleases(
                allowDraft ? eligiblePacks : [.. eligiblePacks.Where(pack => !pack.Manifest.Draft)],
                versionCount
            )
            .OrderBy(pack => pack.Manifest.Id, StringComparer.Ordinal)
            .ThenByDescending(pack => pack.Version, NuGet.Versioning.VersionComparer.VersionRelease)
            .ToList();
        if (jsonOutput is not null)
        {
            CliJsonWriter.WriteDiscover(jsonOutput, CatalogJsonMapper.MapDiscover(packs));
            return 0;
        }

        var hiddenPacksHint = filterComposites
            ? CompositeFilterHint.Format(
                CompositeFilterHint.SelectHiddenPacks(catalogPacks, allowDraft),
                effectivePreferences.DiscoverOnlyComposites,
                "discover.only-composites"
            )
            : null;
        return RenderPacks(packs, hiddenPacksHint, startedAt);
    }

    private int RenderPacks(List<CatalogPack> packs, string? hiddenPacksHint, long startedAt)
    {
        if (packs.Count == 0)
        {
            WriteHint(hiddenPacksHint);
            return console.Fail("No packs were found in configured sources.");
        }

        var table = new Table().Title("[bold]Available packs[/]").Border(TableBorder.Rounded);
        table.AddColumn("[bold]Pack[/]");
        table.AddColumn("[bold]Version[/]");
        table.AddColumn("[bold]Description[/]");
        table.AddColumn("[bold]Tags[/]");
        foreach (var pack in packs)
        {
            table.AddRow(
                Markup.Escape(pack.Manifest.Id),
                Markup.Escape(pack.Manifest.Version),
                Markup.Escape(pack.Manifest.Description ?? "-"),
                Markup.Escape(
                    pack.Manifest.Tags.Count == 0 ? "-" : string.Join(", ", pack.Manifest.Tags)
                )
            );
        }

        console.Render(table);
        console.Info(
            $"Found {packs.Count} packs ({CliDuration.Format(Stopwatch.GetElapsedTime(startedAt))})."
        );
        WriteHint(hiddenPacksHint);
        nextStepRenderer.Render(nextStepAdvisor.Recommend(NextStepContext.PacksDiscovered));
        return 0;
    }

    private void WriteHint(string? hint)
    {
        if (hint is not null)
        {
            console.Info(hint);
        }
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
            CliJsonWriter.WriteDiscover(jsonOutput, null);
        }
    }
}
