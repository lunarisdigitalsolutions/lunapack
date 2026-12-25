namespace Lunapack.Cli.Audit;

internal sealed record ManagedFileScanResult(
    IReadOnlyList<ManagedFileIntegrityResult> Targets,
    int TargetsRecorded
)
{
    public bool IsComplete => Targets.Count == TargetsRecorded;
}
