using Lunapack.Cli.Application.CommandExecution;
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

    private static Task<PackReleaseHistory.History> FindAsync(string manifest) =>
        new PackReleaseHistory(new HistoryGitProcessRunner(manifest)).FindVersionsAsync(
            "source",
            "old",
            CancellationToken.None
        );

    private sealed class HistoryGitProcessRunner(string manifest) : IGitProcessRunner
    {
        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken
        )
        {
            var output =
                arguments.Contains("rev-parse", StringComparer.Ordinal) ? "false\n"
                : arguments.Contains("show", StringComparer.Ordinal) ? manifest
                : arguments.Contains("--name-only", StringComparer.Ordinal) ? "old/pack.yml\n"
                : "1111111111111111111111111111111111111111\n";
            return Task.FromResult(
                ManifestOperationResult<GitProcessOutput>.Success(
                    new GitProcessOutput(output, string.Empty)
                )
            );
        }
    }
}
