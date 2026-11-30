namespace Lunapack.Cli.Packs.Planning;

internal static class PackUpdateRollbackFormatter
{
    private const string IncompleteRollbackMessage =
        "Rollback incomplete; the project may be partially changed.";

    public static string Format(string originalError, PackUpdateRollbackResult rollback)
    {
        if (rollback.IsComplete)
        {
            return originalError;
        }

        var failures = rollback.Failures.Select(failure =>
            $"Unable to restore '{failure.ProjectRelativePath}': {failure.Reason}"
        );
        return string.Join(
            Environment.NewLine,
            [originalError, IncompleteRollbackMessage, .. failures]
        );
    }
}
