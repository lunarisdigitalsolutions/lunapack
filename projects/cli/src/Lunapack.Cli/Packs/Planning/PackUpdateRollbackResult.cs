namespace Lunapack.Cli.Packs.Planning;

internal sealed record PackUpdateRollbackResult(IReadOnlyList<PackUpdateRollbackFailure> Failures)
{
    public bool IsComplete => Failures.Count == 0;
}
