namespace Lunapack.Cli.Policy;

internal sealed record ProjectPolicyFinding(
    string Rule,
    string Severity,
    string Subject,
    string Origin,
    string Message,
    ProjectPolicy.Waiver? Waiver = null
)
{
    public bool IsBlocking =>
        string.Equals(Severity, "error", StringComparison.Ordinal) && Waiver is null;

    public bool IsWaived => Waiver is not null;
}
