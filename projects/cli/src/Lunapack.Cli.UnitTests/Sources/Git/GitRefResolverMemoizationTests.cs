using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.UnitTests.Sources.Git;

public sealed class GitRefResolverMemoizationTests
{
    private static readonly ProjectConfiguration.GitSource Source = new()
    {
        Name = "source",
        Url = "https://example.test/repository.git",
        Ref = "main",
    };

    [Test]
    public async Task ResolveAsync_WhenMemoized_ResolvesEachSourceRefOnce()
    {
        var runner = new StubGitProcessRunner();
        var resolver = new GitRefResolver(runner, memoizeResolutions: true);

        var first = await resolver.ResolveAsync(Source, null, CancellationToken.None);
        var second = await resolver.ResolveAsync(Source, null, CancellationToken.None);

        await Assert.That(first.Value?.ResolvedCommit).IsEqualTo(new string('1', 40));
        await Assert.That(second.Value?.ResolvedCommit).IsEqualTo(new string('1', 40));
        await Assert.That(runner.Invocations.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ResolveAsync_WhenNotMemoized_ResolvesOnEveryCall()
    {
        var runner = new StubGitProcessRunner();
        var resolver = new GitRefResolver(runner);

        await resolver.ResolveAsync(Source, null, CancellationToken.None);
        await resolver.ResolveAsync(Source, null, CancellationToken.None);

        await Assert.That(runner.Invocations.Count).IsEqualTo(2);
    }

    [Test]
    public async Task ResolveAsync_WhenResolutionFails_DoesNotMemoizeFailure()
    {
        var runner = new StubGitProcessRunner(string.Empty);
        var resolver = new GitRefResolver(runner, memoizeResolutions: true);

        var first = await resolver.ResolveAsync(Source, null, CancellationToken.None);
        await resolver.ResolveAsync(Source, null, CancellationToken.None);

        await Assert.That(first.IsSuccess).IsFalse();
        await Assert.That(runner.Invocations.Count).IsEqualTo(2);
    }
}
