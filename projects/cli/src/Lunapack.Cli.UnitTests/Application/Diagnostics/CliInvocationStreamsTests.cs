using Lunapack.Cli.Application;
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

    [Test]
    public async Task RedirectedDiagnostics_KeepLongMessagesAndPathsIntactAndEscapeControls()
    {
        var terminal = new SpectreTestConsole();
        terminal.Profile.Width = 20;
        using var output = new StringWriter();
        using var error = new StringWriter();
        var streams = CliInvocationStreams.Create(
            ["audit", "--format", "json"],
            terminal,
            output,
            error
        );
        var console = new CliConsole(
            streams.DiagnosticConsole,
            CliLogLevel.Info,
            sanitizeOutput: true
        );
        var path = "root/" + new string('x', 5000) + "/file";
        var message = $"A long diagnostic containing {path} and more words";

        console.Error(message + "\r\ninjected\u001b\u0007");
        console.Info(message);

        await Assert
            .That(error.ToString())
            .Contains(message + "\\u000d\\u000ainjected\\u001b\\u0007");
        await Assert.That(error.ToString()).DoesNotContain("\\u000d\\u000a" + path);
        await Assert.That(error.ToString()).DoesNotContain("\u001b");
        await Assert.That(output.ToString()).IsEmpty();
        await Assert.That(terminal.Output).IsEmpty();
        await Assert.That(terminal.Profile.Width).IsEqualTo(20);
    }

    [Test]
    public async Task TextDiagnostics_KeepTheOriginalConsoleAndWidth()
    {
        var terminal = new SpectreTestConsole();
        terminal.Profile.Width = 20;
        using var output = new StringWriter();
        using var error = new StringWriter();
        var streams = CliInvocationStreams.Create(["audit"], terminal, output, error);
        var console = new CliConsole(streams.DiagnosticConsole, CliLogLevel.Info);

        console.Error("A message that is considerably longer than twenty columns");

        await Assert.That(streams.DiagnosticConsole).IsSameReferenceAs(terminal);
        await Assert.That(terminal.Output).Contains("message \nthat");
        await Assert.That(error.ToString()).IsEmpty();
    }
}
