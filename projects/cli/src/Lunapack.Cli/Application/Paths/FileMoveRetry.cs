namespace Lunapack.Cli.Application.Paths;

internal static class FileMoveRetry
{
    internal const int MaximumAttempts = 5;
    private const int InitialDelayMilliseconds = 25;

    internal static void MoveOnWindows(Action move, Action? checkPaths = null)
    {
        if (OperatingSystem.IsWindows())
        {
            Move(move, checkPaths: checkPaths);
            return;
        }

        checkPaths?.Invoke();
        move();
    }

    internal static void Move(
        Action move,
        Action? checkPaths = null,
        Action<int, CancellationToken>? wait = null,
        CancellationToken cancellationToken = default
    )
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            checkPaths?.Invoke();
            try
            {
                move();
                return;
            }
            catch (Exception exception) when (IsTransient(exception))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (attempt == MaximumAttempts)
                {
                    throw;
                }
            }

            WaitAfterFailure(attempt, cancellationToken, wait);
        }
    }

    // Windows can report access denied for a file held by a reader as well as a permanent denial.
    internal static bool IsTransient(Exception exception) =>
        exception is UnauthorizedAccessException
        || exception is IOException ioException
            && (IsSharingViolation(ioException) || (ioException.HResult & 0xffff) == 5);

    internal static bool IsSharingViolation(IOException exception) =>
        (exception.HResult & 0xffff) is 11 or 32 or 33 or 35;

    internal static void WaitAfterFailure(
        int failedAttempt,
        CancellationToken cancellationToken,
        Action<int, CancellationToken>? wait = null
    )
    {
        var delayMilliseconds = InitialDelayMilliseconds * (1 << (failedAttempt - 1));
        if (wait is not null)
        {
            wait(delayMilliseconds, cancellationToken);
        }
        else if (!cancellationToken.CanBeCanceled)
        {
            Thread.Sleep(delayMilliseconds);
        }
        else if (cancellationToken.WaitHandle.WaitOne(delayMilliseconds))
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
