using Lunapack.Cli.Application.Diagnostics;

namespace Lunapack.Cli.Packs.Planning;

internal sealed record PackPlanJsonDocument(
    CliJsonPackPlanResult Result,
    IReadOnlyList<CliJsonFinding> Findings
)
{
    public bool IsRejected =>
        string.Equals(Result.Outcome, PackPlanJsonMapper.Rejected, StringComparison.Ordinal);
}
