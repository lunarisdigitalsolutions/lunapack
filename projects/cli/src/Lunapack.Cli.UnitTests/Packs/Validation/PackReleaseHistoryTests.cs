using System.Globalization;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.Validation;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.UnitTests.Packs.Validation;

public sealed class PackReleaseHistoryTests
{
    [Test]
    [Arguments("id: old # earlier\nversion: 1.0.0 # release\n")]
    [Arguments("packs:\n  - id: old\n    version: 9.0.0\nversion: '1.0.0'\nid: \"old\"\n")]
    public async Task FindVersions_WhenManifestIsValid_ReadsTopLevelValues(string manifest)
    {
        var history = await FindAsync(manifest);

        await Assert.That(history.Versions).IsEquivalentTo(["1.0.0"]);
        await Assert.That(history.IsComplete).IsTrue();
    }

    [Test]
    [Arguments("id: old\nversion: [\n")]
    [Arguments("id: old\n")]
    public async Task FindVersions_WhenManifestIsUnreadable_IsIncomplete(string manifest)
    {
        var history = await FindAsync(manifest);

        await Assert.That(history.Versions).IsEmpty();
        await Assert.That(history.IsComplete).IsFalse();
    }

    [Test]
    public async Task FindVersions_WhenOnlyDependencyUsesId_FindsNothing()
    {
        var history = await FindAsync(
            "id: other\nversion: 2.0.0\npacks:\n  - id: old\n    version: 1.0.0\n"
        );

        await Assert.That(history.Versions).IsEmpty();
        await Assert.That(history.IsComplete).IsTrue();
    }

    [Test]
    [Arguments("rev-parse")]
    [Arguments("--name-only")]
    [Arguments("--format=%H")]
    [Arguments("show")]
    public async Task FindVersions_WhenGitOutputIsTruncated_IsIncomplete(string truncatedCommand)
    {
        // Every output still ends on a line boundary and parses, as a cut copy can.
        var history = await FindAsync(arguments =>
            Respond(arguments, "id: old\nversion: 1.0.0\n") with
            {
                StandardOutputTruncated = arguments.Contains(
                    truncatedCommand,
                    StringComparer.Ordinal
                ),
            }
        );

        await Assert.That(history.IsComplete).IsFalse();
    }

    [Test]
    public async Task FindVersions_WhenManifestExceedsManifestLimit_SkipsManifestAndIsIncomplete()
    {
        var manifest = $"id: old\nversion: 1.0.0\n# {new string('x', 70_000)}\n";

        var history = await FindAsync(arguments => Respond(arguments, manifest), 65_536);

        await Assert.That(history.Versions).IsEmpty();
        await Assert.That(history.IsComplete).IsFalse();
    }

    [Test]
    public async Task FindVersions_WhenPathHasMoreRevisionsThanCap_ReadsCapAndIsIncomplete()
    {
        var revisionLimits = new List<string>();
        var manifests = 0;
        var history = await FindAsync(arguments =>
        {
            if (arguments.Contains("show", StringComparer.Ordinal))
            {
                return new GitProcessOutput($"id: old\nversion: 1.{manifests++}.0\n", string.Empty);
            }

            if (!arguments.Contains("--format=%H", StringComparer.Ordinal))
            {
                return Respond(arguments, string.Empty);
            }

            // Like Git, writes no more revisions than --max-count allows.
            const string option = "--max-count=";
            var limit = arguments.Single(argument =>
                argument.StartsWith(option, StringComparison.Ordinal)
            )[option.Length..];
            revisionLimits.Add(limit);
            return new GitProcessOutput(
                string.Concat(
                    Enumerable
                        .Range(0, Math.Min(1_000, int.Parse(limit, CultureInfo.InvariantCulture)))
                        .Select(index => $"{index:x40}\n")
                ),
                string.Empty
            );
        });

        await Assert.That(revisionLimits).IsEquivalentTo(["201"]);
        await Assert.That(history.Versions.Count).IsEqualTo(200);
        await Assert.That(history.IsComplete).IsFalse();
    }

    private static Task<PackReleaseHistory.History> FindAsync(string manifest) =>
        FindAsync(arguments => Respond(arguments, manifest));

    private static Task<PackReleaseHistory.History> FindAsync(
        Func<IReadOnlyList<string>, GitProcessOutput> respond,
        long? manifestByteLimit = null
    ) =>
        new PackReleaseHistory(new HistoryGitProcessRunner(respond)).FindVersionsAsync(
            "source",
            "old",
            manifestByteLimit ?? ResourceLimits.Default.PackManifestBytes,
            CancellationToken.None
        );

    /// <summary>Answers each command for a complete history with one manifest revision.</summary>
    private static GitProcessOutput Respond(IReadOnlyList<string> arguments, string manifest) =>
        new(
            arguments.Contains("rev-parse", StringComparer.Ordinal) ? "false\n"
                : arguments.Contains("show", StringComparer.Ordinal) ? manifest
                : arguments.Contains("--name-only", StringComparer.Ordinal) ? "old/pack.yml\n"
                : "1111111111111111111111111111111111111111\n",
            string.Empty
        );

    private sealed class HistoryGitProcessRunner(
        Func<IReadOnlyList<string>, GitProcessOutput> respond
    ) : IGitProcessRunner
    {
        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken
        ) => Task.FromResult(ManifestOperationResult<GitProcessOutput>.Success(respond(arguments)));
    }
}
