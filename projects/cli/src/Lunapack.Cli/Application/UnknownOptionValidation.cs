using System.CommandLine;

namespace Lunapack.Cli.Application;

internal static class UnknownOptionValidation
{
    /// <summary>
    /// Reports values that start with <c>-</c> as parse errors. System.CommandLine assigns
    /// unknown options to an argument that still accepts values, so an argument without an upper
    /// limit takes all of them. Use this only when no valid value starts with <c>-</c>.
    /// </summary>
    public static void RejectUnknownOptions(this Argument<string[]> argument) =>
        argument.Validators.Add(result =>
        {
            foreach (var token in result.Tokens)
            {
                if (token.Value.StartsWith('-'))
                {
                    // Same text as System.CommandLine uses for commands without such an argument.
                    result.AddError($"Unrecognized command or argument '{token.Value}'.");
                }
            }
        });
}
