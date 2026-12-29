using Lunapack.Cli.Application.Paths;

namespace Lunapack.Cli.UnitTests.Application.Paths;

public sealed class FileMoveRetryTests
{
    [Test]
    public async Task Scenario_MoveKeepsFailingTransiently_StopsAfterFiveAttempts()
    {
        var failure = new UnauthorizedAccessException("access denied");
        var attempts = 0;
        var delays = new List<int>();

        var thrown = Assert.Throws<UnauthorizedAccessException>(() =>
            FileMoveRetry.Move(
                () =>
                {
                    attempts++;
                    throw failure;
                },
                wait: (milliseconds, _) => delays.Add(milliseconds)
            )
        );

        await Assert.That(thrown == failure).IsTrue();
        await Assert.That(attempts).IsEqualTo(5);
        await Assert.That(delays.SequenceEqual([25, 50, 100, 200])).IsTrue();
    }

    [Test]
    public async Task Scenario_MoveFailsWithNonTransientError_DoesNotRetry()
    {
        var attempts = 0;
        var delays = new List<int>();

        Assert.Throws<FileNotFoundException>(() =>
            FileMoveRetry.Move(
                () =>
                {
                    attempts++;
                    throw new FileNotFoundException();
                },
                wait: (milliseconds, _) => delays.Add(milliseconds)
            )
        );

        await Assert.That(attempts).IsEqualTo(1);
        await Assert.That(delays).IsEmpty();
    }

    [Test]
    public async Task Scenario_CancellationDuringRetryWait_DoesNotMoveAgain()
    {
        using var cancellation = new CancellationTokenSource();
        var attempts = 0;

        var thrown = Assert.Throws<OperationCanceledException>(() =>
            FileMoveRetry.Move(
                () =>
                {
                    attempts++;
                    throw new IOException("sharing violation", unchecked((int)0x80070020));
                },
                wait: (_, _) => cancellation.Cancel(),
                cancellationToken: cancellation.Token
            )
        );

        await Assert.That(thrown.CancellationToken).IsEqualTo(cancellation.Token);
        await Assert.That(attempts).IsEqualTo(1);
    }
}
