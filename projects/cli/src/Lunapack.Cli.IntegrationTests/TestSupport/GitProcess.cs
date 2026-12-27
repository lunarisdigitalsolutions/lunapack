using System.Diagnostics;
using System.Globalization;

namespace Lunapack.Cli.IntegrationTests;

/// <summary>
/// Runs Git to prepare a fixture, independently of the Git configuration of the machine.
/// </summary>
/// <remarks>
/// Git processes that the CLI starts are not affected. They use the configuration of the machine,
/// as they do for a user.
/// </remarks>
internal static class GitProcess
{
    private static readonly (string Name, string Value)[] _configuration =
    [
        ("user.name", "Lunapack Test"),
        ("user.email", "lunapack@example.test"),
        ("commit.gpgSign", "false"),
        ("init.defaultBranch", "main"),
        ("init.templateDir", string.Empty),
        ("core.hooksPath", "/dev/null"),
        ("core.autocrlf", "false"),
        ("core.longpaths", "true"),
        ("credential.helper", string.Empty),
        ("safe.directory", "*"),
        // A background process would keep files of a repository open that a test deletes.
        ("gc.auto", "0"),
        ("maintenance.auto", "false"),
    ];

    public static async Task<string> InvokeAsync(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory };
        Isolate(startInfo.Environment);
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

    private static void Isolate(IDictionary<string, string?> environment)
    {
        var inherited = environment.Keys.Where(name =>
            name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)
        );
        foreach (var name in inherited.ToArray())
        {
            environment.Remove(name);
        }

        environment["GIT_CONFIG_NOSYSTEM"] = "1";
        environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        environment["GIT_CONFIG_COUNT"] = _configuration.Length.ToString(
            CultureInfo.InvariantCulture
        );
        for (var index = 0; index < _configuration.Length; index++)
        {
            environment[$"GIT_CONFIG_KEY_{index}"] = _configuration[index].Name;
            environment[$"GIT_CONFIG_VALUE_{index}"] = _configuration[index].Value;
        }
    }
}
