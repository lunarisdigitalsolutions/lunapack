using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Packs.Commands;

/// <summary>
/// Writes the JSON document of one lifecycle dry run. A run that ends without a plan writes the
/// failure envelope, so standard output always contains exactly one document.
/// </summary>
internal sealed class PackPlanJsonOutput
{
    private readonly string _command;
    private readonly TextWriter _output;
    private bool _isWritten;

    private PackPlanJsonOutput(string command, TextWriter output)
    {
        _command = command;
        _output = output;
    }

    public PackPlanTrace Trace { get; } = new();

    /// <summary>
    /// Runs a command that ends with one document.
    /// </summary>
    public static async Task<int> RunAsync(
        string command,
        TextWriter output,
        Func<PackPlanJsonOutput, Task<int>> execute
    )
    {
        var json = new PackPlanJsonOutput(command, output);
        try
        {
            return await execute(json);
        }
        finally
        {
            if (!json._isWritten)
            {
                CliJsonWriter.WriteFailure(output, command);
            }
        }
    }

    /// <summary>
    /// Writes a plan and returns the exit code that the text preview has for it.
    /// </summary>
    public int Write(PackPlanJsonDocument document)
    {
        // Without project state there is no plan, only a failure.
        if (Trace.State is null)
        {
            return 1;
        }

        CliJsonWriter.WritePackPlan(_output, _command, document.Result, document.Findings);
        _isWritten = true;
        return document.IsRejected ? 1 : 0;
    }
}
