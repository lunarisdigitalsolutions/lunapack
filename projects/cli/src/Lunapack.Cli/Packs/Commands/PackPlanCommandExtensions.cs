using System.CommandLine;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Diagnostics;

namespace Lunapack.Cli.Packs.Commands;

internal static class PackPlanCommandExtensions
{
    /// <summary>
    /// Adds <c>--format</c> to a lifecycle command and sets an action that runs in that format.
    /// </summary>
    /// <param name="promptOptions">The options of the command that require prompts.</param>
    /// <param name="execute">Runs the command. Its output argument is null for text output.</param>
    public static void SetPlanAction(
        this Command command,
        Argument<string[]> packReferences,
        Option<bool> dryRunOption,
        Option<bool>[] promptOptions,
        CliConsole console,
        Func<ParseResult, PackPlanJsonOutput?, CancellationToken, Task<int>> execute,
        Option? directoryOption,
        params Option[] dashlessOptions
    )
    {
        var formatOption = CliOutputFormatOption.Create();
        command.Options.Add(formatOption);
        command.RejectOptionsAsValues(directoryOption, [.. dashlessOptions, formatOption]);
        command.SetAction(
            async (parseResult, cancellationToken) =>
            {
                var formatValue = parseResult.GetValue(formatOption);
                if (!CliOutputFormatOption.TryParse(formatValue, out var format))
                {
                    return console.Fail(
                        CliOutputFormatOption.FormatUnsupportedMessage(formatValue)
                    );
                }

                if (format != CliOutputFormat.Json)
                {
                    return await execute(parseResult, null, cancellationToken);
                }

                var usageError = FindUsageError(
                    parseResult.GetValue(dryRunOption),
                    parseResult.GetValue(packReferences)?.Length ?? 0,
                    Array.Find(promptOptions, parseResult.GetValue)?.Name
                );
                return await PackPlanJsonOutput.RunAsync(
                    command.Name,
                    parseResult.InvocationConfiguration.Output,
                    json =>
                        usageError is null
                            ? execute(parseResult, json, cancellationToken)
                            : Task.FromResult(console.Fail(usageError))
                );
            }
        );
    }

    private static string? FindUsageError(bool dryRun, int referenceCount, string? promptOption) =>
        !dryRun ? "--format json requires --dry-run."
        : referenceCount > 1
            ? "--format json supports one pack reference. Run the command once for each pack."
        : promptOption is not null
            ? $"--format json cannot be combined with {promptOption}, which asks questions."
        : null;
}
