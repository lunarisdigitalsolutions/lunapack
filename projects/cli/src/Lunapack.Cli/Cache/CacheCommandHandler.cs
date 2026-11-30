using System.CommandLine;
using Lunapack.Cli.Application;

namespace Lunapack.Cli.Cache;

internal sealed class CacheCommandHandler(
    CacheInventoryService inventoryService,
    CacheCleanupService cleanupService,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    CliConsole console
)
{
    public Command CreateCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = new Command("cache", "Inspect and safely clean LunaPack cache data.");
        command.Subcommands.Add(CreateInfoCommand(projectDirectory, workspaceOption));
        command.Subcommands.Add(
            CreateCleanupCommand(
                "clean",
                "Remove every inactive LunaPack cache entry.",
                projectDirectory,
                workspaceOption
            )
        );
        command.Subcommands.Add(CreatePruneCommand(projectDirectory, workspaceOption));
        return command;
    }

    private Command CreateInfoCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = new Command("info", "Report cache locations, sizes, ages, and active state.");
        command.SetAction(parseResult =>
            RunInfo(
                workspaceDirectoryResolver.Resolve(
                    projectDirectory,
                    parseResult.GetValue(workspaceOption)
                )
            )
        );
        return command;
    }

    private Command CreateCleanupCommand(
        string name,
        string description,
        string projectDirectory,
        Option<string?> workspaceOption
    )
    {
        var yesOption = CreateYesOption();
        var command = new Command(name, description) { yesOption };
        command.SetAction(parseResult =>
            RunCleanup(
                workspaceDirectoryResolver.Resolve(
                    projectDirectory,
                    parseResult.GetValue(workspaceOption)
                ),
                minimumAgeDays: null,
                parseResult.GetValue(yesOption)
            )
        );
        return command;
    }

    private Command CreatePruneCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var daysOption = new Option<int>("--days")
        {
            Description = "Remove inactive entries at least this many days old.",
            Required = true,
        };
        var yesOption = CreateYesOption();
        var command = new Command("prune", "Remove inactive LunaPack cache entries by age.")
        {
            daysOption,
            yesOption,
        };
        command.SetAction(parseResult =>
            RunCleanup(
                workspaceDirectoryResolver.Resolve(
                    projectDirectory,
                    parseResult.GetValue(workspaceOption)
                ),
                parseResult.GetValue(daysOption),
                parseResult.GetValue(yesOption)
            )
        );
        return command;
    }

    private int RunInfo(string projectDirectory)
    {
        var inventory = inventoryService.Inspect(projectDirectory);
        new CacheCommandOutput(console).WriteInventory(inventory);
        return HasInventoryErrors(inventory) ? 1 : 0;
    }

    private int RunCleanup(string projectDirectory, int? minimumAgeDays, bool yes)
    {
        if (minimumAgeDays < 0)
        {
            return console.Fail("--days must be a non-negative integer.");
        }

        var inventory = inventoryService.Inspect(projectDirectory);
        var selection = CacheInventoryService.Select(inventory, minimumAgeDays);
        var output = new CacheCommandOutput(console);
        output.WriteInventory(inventory, selection);
        if (selection.Entries.Count == 0)
        {
            console.Info("No inactive cache entries are eligible for removal.");
            return HasInventoryErrors(inventory) ? 1 : 0;
        }

        if (!yes)
        {
            if (!console.IsInteractive)
            {
                return console.Fail(
                    "Cache cleanup requires confirmation. Re-run with --yes in non-interactive mode."
                );
            }

            if (
                !console.Confirm(
                    $"Remove {selection.Entries.Count} cache entries ({CacheCommandOutput.FormatBytes(selection.SizeBytes)})?",
                    defaultValue: false
                )
            )
            {
                console.Info("Cache cleanup cancelled.");
                return HasInventoryErrors(inventory) ? 1 : 0;
            }
        }

        var result = cleanupService.Remove(selection);
        output.WriteCleanupResult(result);
        return HasInventoryErrors(inventory) || !result.IsSuccess ? 1 : 0;
    }

    private static Option<bool> CreateYesOption() =>
        new("--yes") { Description = "Confirm deletion without an interactive prompt." };

    private static bool HasInventoryErrors(CacheInventory inventory) =>
        inventory.Locations.Any(location => location.Errors.Count > 0);
}
