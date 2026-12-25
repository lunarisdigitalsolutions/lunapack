using System.Text.RegularExpressions;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources.Git;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Lunapack.Cli.Packs.Validation;

/// <summary>Finds earlier versions of a pack in the Git history of a local source.</summary>
internal sealed class PackReleaseHistory(IGitProcessRunner gitProcessRunner)
{
    private const int MaximumRevisions = 200;

    /// <summary>
    /// The longest list of changed manifest paths that is read; a longer list gives an
    /// unavailable history. The list has one line for each commit that added or removed the ID
    /// in a manifest, and a history with more than <see cref="MaximumRevisions"/> manifest
    /// revisions is incomplete anyway. 4 MiB holds 1,000 such lines even when every path is
    /// 4,096 bytes long, the longest path Linux accepts, so the 64 MiB safeguard of the other
    /// Git path enumerations would only add memory use here.
    /// </summary>
    internal const long MaximumChangedPathListBytes = 4L * 1024 * 1024;

    // Git writes "true" or "false" and a line feed.
    private const long ShallowStateBytes = 16;

    // One revision per line: a SHA-256 object name, the longest Git writes, and a line feed.
    private const int RevisionLineBytes = 65;
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <param name="Versions">Versions with evidence in the history.</param>
    /// <param name="IsComplete">Whether the full history was available and searched.</param>
    internal sealed record History(IReadOnlySet<string> Versions, bool IsComplete);

    public static History Unavailable { get; } =
        new(new HashSet<string>(StringComparer.Ordinal), IsComplete: false);

    /// <param name="sourceDirectory">The local source directory inside a Git work tree.</param>
    /// <param name="packId">The pack ID to find.</param>
    /// <param name="manifestByteLimit">
    /// The pack manifest limit. A larger manifest in the history is not read, and the history is
    /// then reported as incomplete.
    /// </param>
    public async Task<History> FindVersionsAsync(
        string sourceDirectory,
        string packId,
        long manifestByteLimit,
        CancellationToken cancellationToken
    )
    {
        var shallow = await ReadAsync(
            sourceDirectory,
            ["rev-parse", "--is-shallow-repository"],
            ShallowStateBytes,
            "Git shallow repository state",
            cancellationToken
        );
        if (shallow is null)
        {
            return Unavailable;
        }

        var changedPaths = await ListChangedPathsAsync(sourceDirectory, packId, cancellationToken);
        if (changedPaths is null)
        {
            return Unavailable;
        }

        var versions = new HashSet<string>(StringComparer.Ordinal);
        var isComplete = string.Equals(shallow.Trim(), "false", StringComparison.Ordinal);
        var remaining = MaximumRevisions;
        foreach (var path in SplitLines(changedPaths).Distinct(StringComparer.Ordinal))
        {
            var log = await ListRevisionsAsync(
                sourceDirectory,
                path,
                remaining + 1,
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

                var manifest = await ReadAsync(
                    sourceDirectory,
                    ["show", $"{revision}:./{path}"],
                    manifestByteLimit,
                    "Pack release history manifest",
                    cancellationToken
                );
                if (manifest is null || ReadRelease(manifest) is not { } release)
                {
                    isComplete = false;
                }
                else if (string.Equals(release.Id, packId, StringComparison.Ordinal))
                {
                    versions.Add(release.Version);
                }
            }
        }

        return new History(versions, isComplete);
    }

    /// <summary>
    /// Lists the manifests that ever contained the ID, one path per line for each commit that
    /// added or removed it.
    /// </summary>
    private Task<string?> ListChangedPathsAsync(
        string sourceDirectory,
        string packId,
        CancellationToken cancellationToken
    ) =>
        ReadAsync(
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
                $"^id:[[:space:]]*[\"']?{Regex.Escape(packId)}[\"']?[[:space:]]*(#.*)?$",
                "--",
                $":(glob)**/{PackManifestStore.FileName}",
            ],
            MaximumChangedPathListBytes,
            "Pack release history path enumeration",
            cancellationToken
        );

    /// <summary>
    /// Lists up to <paramref name="revisionLimit"/> revisions that added or changed the path, so
    /// the output stays below its limit however long the history of the path is.
    /// </summary>
    private Task<string?> ListRevisionsAsync(
        string sourceDirectory,
        string path,
        int revisionLimit,
        CancellationToken cancellationToken
    ) =>
        ReadAsync(
            sourceDirectory,
            [
                "log",
                "--no-renames",
                "--diff-filter=AM",
                "--format=%H",
                $"--max-count={revisionLimit}",
                "--",
                path,
            ],
            (long)revisionLimit * RevisionLineBytes,
            "Pack release history revision enumeration",
            cancellationToken
        );

    /// <summary>
    /// Reads the complete standard output of a Git command, or null when the command failed or
    /// its output is longer than <paramref name="byteLimit"/>.
    /// </summary>
    private async Task<string?> ReadAsync(
        string sourceDirectory,
        IReadOnlyList<string> arguments,
        long byteLimit,
        string outputName,
        CancellationToken cancellationToken
    )
    {
        // core.quotePath keeps non-ASCII paths readable for the follow-up commands.
        string[] command = ["-C", sourceDirectory, "-c", "core.quotePath=false", .. arguments];
        var result = await gitProcessRunner.RunBoundedAsync(
            command,
            _timeout,
            byteLimit,
            outputName,
            GitTransportMode.SecureOnly,
            null,
            cancellationToken
        );

        // A history that was read from cut output must never count as complete.
        return result.Value is { StandardOutputTruncated: false } output
            ? output.StandardOutput
            : null;
    }

    /// <summary>Reads the ID and version of a manifest, or null when it is not usable.</summary>
    private static (string Id, string Version)? ReadRelease(string manifest)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(manifest));
            return
                stream.Documents is [{ RootNode: YamlMappingNode root }, ..]
                && ReadScalar(root, "id") is { } id
                && ReadScalar(root, "version") is { } version
                ? (id, version)
                : null;
        }
        catch (YamlException)
        {
            return null;
        }
    }

    private static string? ReadScalar(YamlMappingNode node, string name) =>
        node.Children.TryGetValue(new YamlScalarNode(name), out var value)
            ? (value as YamlScalarNode)?.Value
            : null;

    private static string[] SplitLines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
