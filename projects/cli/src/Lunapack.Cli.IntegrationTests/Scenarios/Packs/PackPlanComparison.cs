using System.Text.Json;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

/// <summary>
/// Compares a JSON plan with the workspace before and after the real command.
/// </summary>
internal static class PackPlanComparison
{
    private const string Directory = "directory";

    /// <summary>
    /// Applies the packs and sources of a plan to the state before the command. Everything that
    /// the plan does not list must stay as it was.
    /// </summary>
    public static ProjectStateSnapshot Predict(ProjectStateSnapshot before, JsonElement plan)
    {
        var requested = new SortedSet<string>(before.RequestedPacks, StringComparer.Ordinal);
        var sources = new SortedSet<string>(before.Sources, StringComparer.Ordinal);
        var installed = new SortedDictionary<string, string>(
            before.InstalledPacks,
            StringComparer.Ordinal
        );
        foreach (var pack in plan.GetProperty("packs").EnumerateArray())
        {
            var id = Text(pack, "id");
            var previousId = OptionalText(pack, "previousId") ?? id;
            var change = Text(pack, "change");
            if (
                installed.GetValueOrDefault(previousId) is var fromVersion
                && !string.Equals(
                    fromVersion,
                    OptionalText(pack, "fromVersion"),
                    StringComparison.Ordinal
                )
            )
            {
                throw new InvalidOperationException(
                    $"The plan names another installed version of '{previousId}' than '{fromVersion}'."
                );
            }

            installed.Remove(previousId);
            if (OptionalText(pack, "toVersion") is { } toVersion)
            {
                installed.Add(id, toVersion);
            }

            requested.Remove(previousId);
            if (
                pack.GetProperty("direct").GetBoolean()
                && change is not ("remove" or "keep-as-dependency")
            )
            {
                requested.Add(id);
            }
        }

        foreach (var source in plan.GetProperty("sources").EnumerateArray())
        {
            var name = Text(source, "name");
            var isNew = Text(source, "change") is "add";
            if (isNew == sources.Contains(name))
            {
                throw new InvalidOperationException(
                    $"The plan is wrong about whether source '{name}' is configured."
                );
            }

            sources.Add(name);
        }

        return new(requested, sources, installed);
    }

    /// <summary>
    /// Lists each planned file whose state does not match its actions, and each changed file that
    /// the plan does not list.
    /// </summary>
    public static IEnumerable<string> FindFileDifferences(
        SortedDictionary<string, string> before,
        SortedDictionary<string, string> after,
        JsonElement plan
    )
    {
        var planned = plan.GetProperty("files")
            .EnumerateArray()
            .ToLookup(file => Text(file, "targetPath"), StringComparer.Ordinal);
        var backups = planned
            .SelectMany(files => files)
            .Select(file => OptionalText(file, "backupPath"))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var unexpected = before
            .Keys.Union(after.Keys, StringComparer.Ordinal)
            .Where(path =>
                path is not ("lunapack.yml" or "lunapack-lock.yml" or PackPlanScenario.HookMarker)
                && (before.GetValueOrDefault(path) ?? after[path]) is not Directory
                && !IsSame(before, after, path)
                && !planned.Contains(path)
                && !backups.Contains(path)
            )
            .Select(path => $"{path} changed without an entry in the plan");
        return unexpected.Concat(
            planned.SelectMany(files =>
                files
                    .Where(file => !IsApplied(before, after, files.Key, file, [.. files]))
                    .Select(file => $"{files.Key} does not match '{Text(file, "action")}'")
            )
        );
    }

    /// <param name="all">All actions for the path. A pack can merge into a file that another creates.</param>
    private static bool IsApplied(
        SortedDictionary<string, string> before,
        SortedDictionary<string, string> after,
        string path,
        JsonElement file,
        JsonElement[] all
    )
    {
        var existed = before.ContainsKey(path);
        var exists = after.ContainsKey(path);
        var isSame = IsSame(before, after, path);
        return Text(file, "action") switch
        {
            "create" => !existed && exists,
            "overwrite" => existed && exists && !isSame,
            "backup-and-overwrite" => existed
                && exists
                && !isSame
                && OptionalText(file, "backupPath") is { } backupPath
                && !before.ContainsKey(backupPath)
                && string.Equals(
                    after.GetValueOrDefault(backupPath),
                    before[path],
                    StringComparison.Ordinal
                ),
            "merge-json" or "merge-section" => existed && exists && !isSame,
            // The lines can already be there, and another pack can create the file.
            "merge-lines" => exists
                && (existed || Array.Exists(all, other => Text(other, "action") is "create")),
            "delete" => existed && !exists,
            "remove-section" => existed && exists && !isSame,
            "keep" or "preserve" or "retain" or "skip" => existed && isSame,
            "forget" => !existed && !exists,
            var action => throw new InvalidOperationException(
                $"No scenario expects the action '{action}'."
            ),
        };
    }

    private static bool IsSame(
        SortedDictionary<string, string> before,
        SortedDictionary<string, string> after,
        string path
    ) =>
        string.Equals(
            before.GetValueOrDefault(path),
            after.GetValueOrDefault(path),
            StringComparison.Ordinal
        );

    private static string Text(JsonElement element, string name) =>
        OptionalText(element, name)
        ?? throw new InvalidOperationException($"The plan has no value for '{name}'.");

    private static string? OptionalText(JsonElement element, string name) =>
        element.GetProperty(name).GetString();
}
