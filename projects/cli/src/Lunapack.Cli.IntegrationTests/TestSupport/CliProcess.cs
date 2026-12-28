using System.Diagnostics;
using System.Text;

namespace Lunapack.Cli.IntegrationTests;

/// <summary>
/// Runs the CLI under test. The default is the managed build next to the tests. Set
/// <c>LUNAPACK_TEST_CLI_PATH</c> to the absolute path of a prebuilt <c>luna</c> executable to test
/// that binary instead, for example the published native build.
/// </summary>
internal static class CliProcess
{
    public const string ProfileDirectoryName = ".lunapack-test-profile";

    private const string PathVariable = "LUNAPACK_TEST_CLI_PATH";

    private static readonly string? _prebuiltPath = Environment.GetEnvironmentVariable(PathVariable)
        is { Length: > 0 } path
        ? path
        : null;
    private static int _startCount;

    public static async Task<CliResult> InvokeAsync(
        string workingDirectory,
        params string[] arguments
    ) => await InvokeCoreAsync(workingDirectory, arguments);

    public static async Task<CliResult> InvokeAsync(
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        params string[] arguments
    ) => await InvokeCoreAsync(workingDirectory, arguments, environment);

    [Before(TestSession)]
    public static void RequirePrebuiltCli()
    {
        if (
            _prebuiltPath is not null
            && !(Path.IsPathFullyQualified(_prebuiltPath) && File.Exists(_prebuiltPath))
        )
        {
            throw new InvalidOperationException(
                $"{PathVariable} must be the absolute path of an existing luna executable, but is '{_prebuiltPath}'."
            );
        }
    }

    [After(TestSession)]
    public static void ReportCli()
    {
        // TUnit captures Console output of hooks and does not show it.
        using var output = new StreamWriter(Console.OpenStandardOutput());
        output.WriteLine(
            $"CLI under test: {(_prebuiltPath is null ? $"managed build {ManagedPath}" : $"prebuilt executable {_prebuiltPath}")} ({_startCount} processes)"
        );
    }

    private static string ManagedPath => Path.Combine(AppContext.BaseDirectory, "luna.dll");

    private static async Task<CliResult> InvokeCoreAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment = null
    )
    {
        var startInfo = new ProcessStartInfo(_prebuiltPath ?? "dotnet")
        {
            WorkingDirectory = workingDirectory,
            StandardOutputEncoding = arguments.Contains("export-patch", StringComparer.Ordinal)
                ? Encoding.UTF8
                : null,
        };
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

        if (_prebuiltPath is null)
        {
            startInfo.ArgumentList.Add(ManagedPath);
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Interlocked.Increment(ref _startCount);
        var (exitCode, standardOutput, standardError) = await TestProcess.RunAsync(startInfo);
        return new CliResult(exitCode, standardOutput, standardError);
    }
}
