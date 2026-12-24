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
    [Arguments(70_000, true)]
    [Arguments(69_999, false)]
    public async Task FindVersions_WhenManifestIsAtManifestLimit_IsCompleteOnlyWithinLimit(
        int manifestByteLimit,
        bool isComplete
    )
    {
        const string start = "id: old\nversion: 1.0.0\n# ";
        var manifest = $"{start}{new string('x', 70_000 - start.Length - 1)}\n";

        var history = await FindAsync(arguments => Respond(arguments, manifest), manifestByteLimit);

        await Assert.That(manifest.Length).IsEqualTo(70_000);
        string[] versions = isComplete ? ["1.0.0"] : [];
        await Assert.That(history.Versions).IsEquivalentTo(versions);
        await Assert.That(history.IsComplete).IsEqualTo(isComplete);
    }

    [Test]
    [Arguments(0, true)]
    [Arguments(1, false)]
    public async Task FindVersions_WhenChangedPathListIsAtItsLimit_IsUnavailableOnlyAboveLimit(
        int bytesAboveLimit,
        bool isAvailable
    )
    {
        const string path = "old/pack.yml\n";
        var length = PackReleaseHistory.MaximumChangedPathListBytes + bytesAboveLimit;
        var changedPaths =
            $"{new string('a', (int)(length % path.Length) + path.Length - 1)}\n"
            + string.Concat(Enumerable.Repeat(path, (int)(length / path.Length) - 1));
        var commands = 0;

        var history = await FindAsync(arguments =>
        {
            commands++;
            return arguments.Contains("--name-only", StringComparer.Ordinal)
                ? new GitProcessOutput(changedPaths, string.Empty)
                : Respond(arguments, "id: old\nversion: 1.0.0\n");
        });

        await Assert.That(changedPaths.Length).IsEqualTo((int)length);
        string[] versions = isAvailable ? ["1.0.0"] : [];
        await Assert.That(history.Versions).IsEquivalentTo(versions);
        await Assert.That(history.IsComplete).IsEqualTo(isAvailable);

        // Above the limit nothing follows the shallow state and the path list. Within it, each
        // of the two paths has its revisions listed and its one manifest read.
        await Assert.That(commands).IsEqualTo(isAvailable ? 6 : 2);
    }

    [Test]
    public async Task FindVersions_WhenPathHasMoreRevisionsThanCap_ReadsCapAndIsIncomplete()
    {
        var revisionLimits = new List<int>();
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

            var limit = ReadRevisionLimit(arguments);
            revisionLimits.Add(limit);
            return ListRevisions(1_000, limit, 40);
        });

        await Assert.That(revisionLimits).IsEquivalentTo([201]);
        await Assert.That(history.Versions.Count).IsEqualTo(200);
        await Assert.That(history.IsComplete).IsFalse();
    }

    [Test]
    [Arguments(200, 0, "201,1", true)]
    [Arguments(150, 50, "201,51", true)]
    [Arguments(200, 1, "201,1", false)]
    [Arguments(150, 51, "201,51", false)]
    [Arguments(201, 0, "201", false)]
    public async Task FindVersions_WhenRevisionsOfTwoPathsAreAtCap_IsCompleteOnlyWithinCap(
        int firstPathRevisions,
        int secondPathRevisions,
        string expectedRevisionLimits,
        bool isComplete
    )
    {
        var revisionLimits = new List<int>();
        var manifests = 0;
        var history = await FindAsync(arguments =>
        {
            if (arguments.Contains("rev-parse", StringComparer.Ordinal))
            {
                return Respond(arguments, string.Empty);
            }

            if (arguments.Contains("--name-only", StringComparer.Ordinal))
            {
                return new GitProcessOutput("first/pack.yml\nsecond/pack.yml\n", string.Empty);
            }

            if (arguments.Contains("show", StringComparer.Ordinal))
            {
                return new GitProcessOutput($"id: old\nversion: 1.{manifests++}.0\n", string.Empty);
            }

            var limit = ReadRevisionLimit(arguments);
            revisionLimits.Add(limit);
            return ListRevisions(
                string.Equals(arguments[^1], "first/pack.yml", StringComparison.Ordinal)
                    ? firstPathRevisions
                    : secondPathRevisions,
                limit,
                64
            );
        });

        await Assert
            .That(
                string.Join(
                    ',',
                    revisionLimits.Select(limit => limit.ToString(CultureInfo.InvariantCulture))
                )
            )
            .IsEqualTo(expectedRevisionLimits);
        await Assert.That(history.Versions.Count).IsEqualTo(200);
        await Assert.That(manifests).IsEqualTo(200);
        await Assert.That(history.IsComplete).IsEqualTo(isComplete);
    }

    private static int ReadRevisionLimit(IReadOnlyList<string> arguments)
    {
        const string option = "--max-count=";
        return int.Parse(
            arguments.Single(argument => argument.StartsWith(option, StringComparison.Ordinal))[
                option.Length..
            ],
            CultureInfo.InvariantCulture
        );
    }

    /// <summary>Like Git, writes no more revisions than <c>--max-count</c> allows.</summary>
    /// <param name="objectNameLength">40 for a SHA-1 object name, 64 for SHA-256.</param>
    private static GitProcessOutput ListRevisions(int revisions, int limit, int objectNameLength) =>
        new(
            string.Concat(
                Enumerable
                    .Range(0, Math.Min(revisions, limit))
                    .Select(index =>
                        index
                            .ToString("x", CultureInfo.InvariantCulture)
                            .PadLeft(objectNameLength, '0') + "\n"
                    )
            ),
            string.Empty
        );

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
