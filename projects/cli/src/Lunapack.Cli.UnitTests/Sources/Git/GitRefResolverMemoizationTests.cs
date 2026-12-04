using Lunapack.Cli.Application.CommandExecution;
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
    public async Task ResolveAsync_WhenConcurrent_SharesOneInFlightResolution()
    {
        var runner = new ControlledGitProcessRunner();
        var resolver = new GitRefResolver(runner, memoizeResolutions: true);

        var first = resolver.ResolveAsync(Source, null, CancellationToken.None);
        var second = resolver.ResolveAsync(Source, null, CancellationToken.None);

        await Assert.That(runner.InvocationCount).IsEqualTo(1);
        runner.Complete(
            0,
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput($"{new string('1', 40)}\trefs/heads/main\n", string.Empty)
            )
        );
        var results = await Task.WhenAll(first, second);

        await Assert.That(results.All(result => result.IsSuccess)).IsTrue();
        await Assert.That(ReferenceEquals(results[0], results[1])).IsTrue();
        await Assert.That(ReferenceEquals(results[0].Value, results[1].Value)).IsTrue();
    }

    [Test]
    public async Task ResolveAsync_WhenFullKeyDiffers_DoesNotShareResolution()
    {
        var runner = new StubGitProcessRunner();
        var resolver = new GitRefResolver(runner, memoizeResolutions: true);

        await resolver.ResolveAsync(
            Source with
            {
                TimeoutSeconds = 1,
            },
            null,
            CancellationToken.None
        );
        await resolver.ResolveAsync(
            Source with
            {
                TimeoutSeconds = 2,
            },
            null,
            CancellationToken.None
        );

        await Assert.That(runner.Invocations.Count).IsEqualTo(2);
    }

    [Test]
    public async Task ResolveAsync_WhenOneCallerCancels_DoesNotCancelSharedResolution()
    {
        var runner = new ControlledGitProcessRunner();
        var resolver = new GitRefResolver(runner, memoizeResolutions: true);
        using var cancellation = new CancellationTokenSource();
        var canceledCaller = resolver.ResolveAsync(Source, null, cancellation.Token);
        var remainingCaller = resolver.ResolveAsync(Source, null, CancellationToken.None);

        cancellation.Cancel();
        var canceled = false;
        try
        {
            await canceledCaller;
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        await Assert.That(canceled).IsTrue();
        await Assert.That(runner.InvocationCount).IsEqualTo(1);
        await Assert.That(runner.CancellationTokens.Single().CanBeCanceled).IsTrue();
        await Assert.That(runner.CancellationTokens.Single().IsCancellationRequested).IsFalse();

        runner.Complete(
            0,
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput($"{new string('1', 40)}\trefs/heads/main\n", string.Empty)
            )
        );
        var result = await remainingCaller;
        var memoized = await resolver.ResolveAsync(Source, null, CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(ReferenceEquals(result, memoized)).IsTrue();
        await Assert.That(runner.InvocationCount).IsEqualTo(1);
    }

    [Test]
    public async Task ResolveAsync_WhenOnlyCallerCancels_CancelsAndEvictsSharedResolution()
    {
        var runner = new ControlledGitProcessRunner();
        var resolver = new GitRefResolver(runner, memoizeResolutions: true);
        using var cancellation = new CancellationTokenSource();
        var canceledResolution = resolver.ResolveAsync(Source, null, cancellation.Token);

        await Assert.That(runner.InvocationCount).IsEqualTo(1);
        cancellation.Cancel();
        var canceled = false;
        try
        {
            await canceledResolution;
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        var retry = resolver.ResolveAsync(Source, null, CancellationToken.None);

        await Assert.That(canceled).IsTrue();
        await Assert.That(runner.CancellationTokens[0].IsCancellationRequested).IsTrue();
        await Assert.That(runner.InvocationCount).IsEqualTo(2);
        runner.Complete(
            1,
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput($"{new string('2', 40)}\trefs/heads/main\n", string.Empty)
            )
        );
        await Assert.That((await retry).IsSuccess).IsTrue();
    }

    [Test]
    public async Task ResolveAsync_WhenExactCommitWasMemoized_RechecksRemoteBeforeReuse()
    {
        var runner = new ControlledGitProcessRunner();
        var resolver = new GitRefResolver(runner, memoizeResolutions: true);
        var commit = new string('A', 40);
        var source = Source with { Ref = commit };
        var first = resolver.ResolveAsync(source, null, CancellationToken.None);
        runner.Complete(
            0,
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput(string.Empty, string.Empty)
            )
        );

        var firstResult = await first;
        var second = resolver.ResolveAsync(source, null, CancellationToken.None);
        await Assert.That(runner.InvocationCount).IsEqualTo(2);
        runner.Complete(
            1,
            ManifestOperationResult<GitProcessOutput>.Failure("repository access revoked")
        );
        var secondResult = await second;

        await Assert
            .That(firstResult.RequireValue().ResolvedCommit)
            .IsEqualTo(commit.ToLowerInvariant());
        await Assert.That(secondResult.IsSuccess).IsFalse();
        await Assert.That(secondResult.Error).Contains("repository access revoked");
        await Assert
            .That(
                runner.Arguments.All(arguments =>
                    string.Equals(arguments[^1], "HEAD", StringComparison.Ordinal)
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task ResolveAsync_WhenSharedResolutionFails_AllowsRetry()
    {
        var runner = new ControlledGitProcessRunner();
        var resolver = new GitRefResolver(runner, memoizeResolutions: true);
        var first = resolver.ResolveAsync(Source, null, CancellationToken.None);
        var concurrent = resolver.ResolveAsync(Source, null, CancellationToken.None);

        runner.Complete(0, ManifestOperationResult<GitProcessOutput>.Failure("not found"));
        var failed = await Task.WhenAll(first, concurrent);
        var retry = resolver.ResolveAsync(Source, null, CancellationToken.None);

        await Assert.That(failed.All(result => !result.IsSuccess)).IsTrue();
        await Assert.That(runner.InvocationCount).IsEqualTo(2);
        runner.Complete(
            1,
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput($"{new string('2', 40)}\trefs/heads/main\n", string.Empty)
            )
        );
        await Assert.That((await retry).IsSuccess).IsTrue();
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

    private sealed class ControlledGitProcessRunner : IGitProcessRunner
    {
        private readonly List<IReadOnlyList<string>> _arguments = [];
        private readonly List<CancellationToken> _cancellationTokens = [];
        private readonly List<
            TaskCompletionSource<ManifestOperationResult<GitProcessOutput>>
        > _runs = [];

        public int InvocationCount
        {
            get
            {
                lock (_runs)
                {
                    return _runs.Count;
                }
            }
        }

        public IReadOnlyList<IReadOnlyList<string>> Arguments
        {
            get
            {
                lock (_runs)
                {
                    return [.. _arguments];
                }
            }
        }

        public IReadOnlyList<CancellationToken> CancellationTokens
        {
            get
            {
                lock (_runs)
                {
                    return [.. _cancellationTokens];
                }
            }
        }

        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken
        )
        {
            var completion = new TaskCompletionSource<ManifestOperationResult<GitProcessOutput>>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            lock (_runs)
            {
                _arguments.Add(arguments);
                _runs.Add(completion);
                _cancellationTokens.Add(cancellationToken);
            }

            return completion.Task.WaitAsync(cancellationToken);
        }

        public void Complete(int invocation, ManifestOperationResult<GitProcessOutput> result)
        {
            TaskCompletionSource<ManifestOperationResult<GitProcessOutput>> completion;
            lock (_runs)
            {
                completion = _runs[invocation];
            }

            completion.TrySetResult(result);
        }
    }
}
