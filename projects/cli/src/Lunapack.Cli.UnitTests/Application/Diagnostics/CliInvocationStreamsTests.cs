using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Diagnostics;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Application.Diagnostics;

public sealed class CliInvocationStreamsTests
{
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
