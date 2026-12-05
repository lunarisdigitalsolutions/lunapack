using System.Diagnostics;

namespace Lunapack.Cli.IntegrationTests;

internal static class GitProcess
{
    public static async Task<string> InvokeAsync(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var (exitCode, standardOutput, standardError) = await TestProcess.RunAsync(startInfo);
        if (exitCode != 0)
        {
            throw new InvalidOperationException(
                $"Git failed with code {exitCode}: {standardError}"
            );
        }

        return standardOutput;
    }
}
