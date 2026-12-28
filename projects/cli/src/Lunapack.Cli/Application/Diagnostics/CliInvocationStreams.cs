using Spectre.Console;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliInvocationStreams(
    TextWriter CommandOutput,
    TextWriter RawError,
    TextWriter DiagnosticOutput,
    IAnsiConsole DiagnosticConsole,
    bool RoutesDiagnosticsToError,
    bool IsSbomCommand,
    bool IsPatchExportCommand,
    string? JsonCommand,
    bool HasInteractiveTerminal
)
{
    public SourceProgressReporter CreateSourceProgress(
        CliLogLevel minimumLevel,
        TimeProvider? clock = null
    ) =>
        !IsSbomCommand && minimumLevel <= CliLogLevel.Info
            ? new SourceProgressReporter(
                RawError,
                clock ?? TimeProvider.System,
                showUpdates: HasInteractiveTerminal && !RoutesDiagnosticsToError
            )
            : SourceProgressReporter.Disabled;

    public static CliInvocationStreams Create(
        IReadOnlyList<string> args,
        IAnsiConsole inputConsole,
        TextWriter? commandOutput,
        TextWriter? commandError
    )
    {
        var output = commandOutput ?? Console.Out;
        var rawError = commandError ?? Console.Error;
        CliOutputFormatOption.TryGetCommand(args, out var requestedCommand);
        var isSbomCommand = string.Equals(requestedCommand, "sbom", StringComparison.Ordinal);
        var isPatchExportCommand = string.Equals(
            requestedCommand,
            "export-patch",
            StringComparison.Ordinal
        );
        var routesDiagnosticsToError =
            isSbomCommand
            || isPatchExportCommand
            || CliOutputFormatOption.RoutesDiagnosticsToError(args);
        var diagnosticOutput = routesDiagnosticsToError
            ? new CliSanitizingTextWriter(rawError)
            : rawError;
        var jsonCommand = CliOutputFormatOption.TryGetJsonCommand(
            args,
            out var requestedJsonCommand
        )
            ? requestedJsonCommand
            : null;
        var diagnosticConsole = routesDiagnosticsToError
            ? CreateDiagnosticConsole(inputConsole, diagnosticOutput)
            : inputConsole;
        if (CliOutputFormatOption.IsLifecycleCommand(jsonCommand))
        {
            // A script cannot answer, so lifecycle planning behaves as without a terminal.
            diagnosticConsole.Profile.Capabilities.Interactive = false;
        }

        return new(
            output,
            rawError,
            diagnosticOutput,
            diagnosticConsole,
            routesDiagnosticsToError,
            isSbomCommand,
            isPatchExportCommand,
            jsonCommand,
            commandOutput is null
                && commandError is null
                && inputConsole.Profile.Capabilities.Interactive
                && inputConsole.Profile.Out.IsTerminal
                && !Console.IsErrorRedirected
        );
    }

    private static CliRedirectedConsole CreateDiagnosticConsole(
        IAnsiConsole inputConsole,
        TextWriter output
    )
    {
        var outputConsole = AnsiConsole.Create(
            new AnsiConsoleSettings
            {
                Ansi = AnsiSupport.No,
                ColorSystem = ColorSystemSupport.NoColors,
                Out = new AnsiConsoleOutput(output),
            }
        );
        return new CliRedirectedConsole(inputConsole, outputConsole);
    }
}
