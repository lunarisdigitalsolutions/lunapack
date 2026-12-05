using System.Diagnostics;

namespace Lunapack.Cli.IntegrationTests;

internal static class TestProcess
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(10);

    public static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunAsync(
        ProcessStartInfo startInfo
    )
    {
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardError = true;
        startInfo.RedirectStandardInput = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.UseShellExecute = false;

        using var process =
            Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Unable to start {startInfo.FileName}.");
        process.StandardInput.Close();
        using var stopReading = new CancellationTokenSource();
        var standardOutput = process.StandardOutput.ReadToEndAsync(stopReading.Token);
        var standardError = process.StandardError.ReadToEndAsync(stopReading.Token);
        var exit = process.WaitForExitAsync();
        var completion = Task.WhenAll(exit, standardOutput, standardError);

        try
        {
            await completion.WaitAsync(CommandTimeout);
        }
        catch (TimeoutException exception)
        {
            var waitingFor = exit.IsCompletedSuccessfully ? "output to close" : "process exit";
            Exception cause = exception;
            try
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (InvalidOperationException) when (process.HasExited) { }

                await completion.WaitAsync(CleanupTimeout);
            }
            catch (Exception cleanupException)
            {
                cause = new AggregateException(exception, cleanupException);
                await stopReading.CancelAsync();
            }

            var arguments = string.Join(' ', startInfo.ArgumentList);
            var output = standardOutput.IsCompletedSuccessfully
                ? await standardOutput
                : "(stdout did not close)";
            var error = standardError.IsCompletedSuccessfully
                ? await standardError
                : "(stderr did not close)";
            throw new TimeoutException(
                $"Timed out after {CommandTimeout} waiting for {waitingFor}: {startInfo.FileName} {arguments} (PID {process.Id}) in {startInfo.WorkingDirectory}.\nstdout:\n{output}\nstderr:\n{error}",
                cause
            );
        }

        return (process.ExitCode, await standardOutput, await standardError);
    }
}
