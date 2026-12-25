using System.CommandLine;
using System.CommandLine.Parsing;
using Lunapack.Cli.Packs;

namespace Lunapack.Cli.Application;

internal static class UnknownOptionValidation
{
    /// <summary>
    /// Reports values that start with <c>-</c> as parse errors. System.CommandLine assigns
    /// unknown options to an argument that still accepts values, so an argument without an upper
    /// limit takes all of them. Use this only when no valid value starts with <c>-</c>.
    /// </summary>
    public static void RejectUnknownOptions(this Argument<string[]> argument) =>
        argument.RejectInvalidValues(_ => null);

    /// <summary>
    /// Reports unknown options and values without pack-reference syntax as parse errors, so a
    /// command never processes some references before it fails on an invalid one.
    /// </summary>
    public static void RejectInvalidPackReferences(this Argument<string[]> argument) =>
        argument.RejectInvalidValues(PackReference.FindSyntaxError);

    /// <summary>
    /// Reports option values that are themselves options of the command as parse errors.
    /// System.CommandLine gives an option that needs a value the next token, so
    /// <c>--destination --dry-run</c> would otherwise drop the dry run. This covers every option
    /// in scope, including recursive options of parent commands and options added later.
    /// </summary>
    /// <param name="command">The command whose option values are checked.</param>
    /// <param name="directoryOption">
    /// An option for a directory. Any value that starts with a dash is rejected as an unknown or
    /// mistyped option. The same directory stays available with <c>./</c>.
    /// </param>
    /// <param name="dashlessOptions">
    /// Options without any valid value that starts with a dash. Such values are rejected too.
    /// </param>
    public static void RejectOptionsAsValues(
        this Command command,
        Option? directoryOption = null,
        params Option[] dashlessOptions
    ) =>
        command.Validators.Add(result =>
        {
            var options = GetOptionsInScope(result).ToList();
            var names = options
                .SelectMany(option => option.Aliases.Append(option.Name))
                .Where(name => name.StartsWith('-'))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var option in options)
            {
                foreach (var token in result.GetResult(option)?.Tokens ?? [])
                {
                    if (option == directoryOption && StartsWithDash(token.Value))
                    {
                        result.AddError(
                            $"Option '{option.Name}' requires a directory, but found '{token.Value}'. To use a directory with that name, write './{token.Value}'."
                        );
                    }
                    else if (IsOption(token.Value, names))
                    {
                        result.AddError(
                            $"Option '{option.Name}' requires a value, but found option '{token.Value}'."
                        );
                    }
                    else if (dashlessOptions.Contains(option) && StartsWithDash(token.Value))
                    {
                        result.AddError(
                            $"Option '{option.Name}' requires a value, but found '{token.Value}'."
                        );
                    }
                }
            }
        });

    /// <summary>
    /// Recognizes the dashes and the minus sign that text editors put in place of <c>-</c>.
    /// </summary>
    public static bool StartsWithUnicodeDash(string value) =>
        value.Length > 0 && value[0] is (>= '\u2010' and <= '\u2015') or '\u2212';

    private static bool StartsWithDash(string value) =>
        value.StartsWith('-') || StartsWithUnicodeDash(value);

    private static void RejectInvalidValues(
        this Argument<string[]> argument,
        Func<string, string?> findError
    ) =>
        argument.Validators.Add(result =>
        {
            foreach (var token in result.Tokens)
            {
                // Same text as System.CommandLine uses for commands without such an argument.
                var error = token.Value.StartsWith('-')
                    ? $"Unrecognized command or argument '{token.Value}'."
                    : findError(token.Value);
                if (error is not null)
                {
                    result.AddError(error);
                }
            }
        });

    private static IEnumerable<Option> GetOptionsInScope(CommandResult result)
    {
        IEnumerable<Option> options = result.Command.Options;
        for (var parent = result.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is CommandResult parentCommand)
            {
                options = options.Concat(
                    parentCommand.Command.Options.Where(option => option.Recursive)
                );
            }
        }

        return options;
    }

    /// <summary>
    /// Recognizes option names and bundled short options such as <c>-Da</c>. System.CommandLine
    /// itself reports a missing value before <c>--name=value</c>.
    /// </summary>
    private static bool IsOption(string value, HashSet<string> names) =>
        names.Contains(value)
        || (
            value.Length > 2
            && value.StartsWith('-')
            && value.Skip(1).All(character => names.Contains($"-{character}"))
        );
}
