using System.Text.RegularExpressions;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.Validation;

/// <summary>Finds earlier versions of a pack in the Git history of a local source.</summary>
internal sealed class PackReleaseHistory(IGitProcessRunner gitProcessRunner)
{
    private const int MaximumRevisions = 200;
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <param name="Versions">Versions with evidence in the history.</param>
    /// <param name="IsComplete">Whether the full history was available and searched.</param>
    internal sealed record History(IReadOnlySet<string> Versions, bool IsComplete);

    public static History Unavailable { get; } =
        new(new HashSet<string>(StringComparer.Ordinal), IsComplete: false);

    public async Task<History> FindVersionsAsync(
        string sourceDirectory,
        string packId,
        CancellationToken cancellationToken
    )
    {
        var shallow = await RunAsync(
            sourceDirectory,
            ["rev-parse", "--is-shallow-repository"],
            cancellationToken
        );
        if (shallow is null)
        {
            return Unavailable;
        }

        // Finds manifests that ever contained the ID, then reads each version of those files.
        var changedPaths = await RunAsync(
            sourceDirectory,
            [
                "log",
                "--no-renames",
                "--no-textconv",
                "--no-ext-diff",
                "--relative",
                "--name-only",
                "--format=",
                "-G",
                $"^id:[[:space:]]*[\"']?{Regex.Escape(packId)}[\"']?[[:space:]]*$",
                "--",
                $":(glob)**/{PackManifestStore.FileName}",
            ],
            cancellationToken
        );
        if (changedPaths is null)
        {
            return Unavailable;
        }

        var versions = new HashSet<string>(StringComparer.Ordinal);
        var isComplete = string.Equals(shallow.Trim(), "false", StringComparison.Ordinal);
        var remaining = MaximumRevisions;
        foreach (var path in SplitLines(changedPaths).Distinct(StringComparer.Ordinal))
        {
            var log = await RunAsync(
                sourceDirectory,
                ["log", "--no-renames", "--diff-filter=AM", "--format=%H", "--", path],
                cancellationToken
            );
            if (log is null)
            {
                isComplete = false;
                continue;
            }

            foreach (var revision in SplitLines(log))
            {
                if (remaining-- == 0)
                {
                    return new History(versions, IsComplete: false);
                }

                var manifest = await RunAsync(
                    sourceDirectory,
                    ["show", $"{revision}:./{path}"],
                    cancellationToken
                );
                if (manifest is null)
                {
                    isComplete = false;
                }
                else if (
                    string.Equals(ReadField(manifest, "id"), packId, StringComparison.Ordinal)
                    && ReadField(manifest, "version") is { } version
                )
                {
                    versions.Add(version);
                }
            }
        }

        return new History(versions, isComplete);
    }

    private async Task<string?> RunAsync(
        string sourceDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        // core.quotePath keeps non-ASCII paths readable for the follow-up commands.
        var result = await gitProcessRunner.RunAsync(
            ["-C", sourceDirectory, "-c", "core.quotePath=false", .. arguments],
            _timeout,
            cancellationToken
        );
        return result.Value?.StandardOutput;
    }

    private static string? ReadField(string manifest, string name) =>
        SplitLines(manifest)
            .FirstOrDefault(line => line.StartsWith($"{name}:", StringComparison.Ordinal))
            ?[(name.Length + 1)..].Trim()
            .Trim('"', '\'');

    private static string[] SplitLines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
