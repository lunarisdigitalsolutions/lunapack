using Lunapack.Cli.Application.Diagnostics;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Application.Diagnostics;

public sealed class CliInvocationStreamsTests
{
    [Test]
    [Arguments("install", "json", false)]
    [Arguments("uninstall", "json", false)]
    [Arguments("update", "json", false)]
    [Arguments("install", "text", true)]
    [Arguments("search", "json", true)]
    public async Task Create_WhenCommandPlansAsJson_NeverPrompts(
        string command,
        string format,
        bool isInteractive
    )
    {
        using var console = new SpectreTestConsole();
        console.Profile.Capabilities.Interactive = true;
        await using var output = new StringWriter();

        var streams = CliInvocationStreams.Create(
            [command, "example", "--format", format],
            console,
            output,
            output
        );

        await Assert
            .That(streams.DiagnosticConsole.Profile.Capabilities.Interactive)
            .IsEqualTo(isInteractive);
    }
}
