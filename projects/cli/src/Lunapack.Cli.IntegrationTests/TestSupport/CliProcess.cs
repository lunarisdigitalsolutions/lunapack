using System.Diagnostics;

namespace Lunapack.Cli.IntegrationTests;

internal static class CliProcess
{
    public const string ProfileDirectoryName = ".lunapack-test-profile";

    public static async Task<CliResult> InvokeAsync(
        string workingDirectory,
        params string[] arguments
    ) => await InvokeCoreAsync(workingDirectory, arguments);

    public static async Task<CliResult> InvokeAsync(
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        params string[] arguments
    ) => await InvokeCoreAsync(workingDirectory, arguments, environment);

    private static async Task<CliResult> InvokeCoreAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment = null
    )
    {
        var cliAssemblyPath = Path.Combine(AppContext.BaseDirectory, "luna.dll");
        var startInfo = new ProcessStartInfo("dotnet") { WorkingDirectory = workingDirectory };
        startInfo.Environment["NO_COLOR"] = "1";
        startInfo.Environment["LUNAPACK_USER_PROFILE"] = Path.Combine(
            workingDirectory,
            ProfileDirectoryName
        );
        if (environment is not null)
        {
            foreach (var entry in environment)
            {
                startInfo.Environment[entry.Key] = entry.Value;
            }
        }

        startInfo.ArgumentList.Add(cliAssemblyPath);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var (exitCode, standardOutput, standardError) = await TestProcess.RunAsync(startInfo);
        return new CliResult(exitCode, standardOutput, standardError);
    }
}
