using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Policy;

internal static class ProjectPolicyReporter
{
    public static ManifestOperationResult<bool> Enforce(
        CliConsole console,
        ProjectPolicyEvaluation evaluation
    )
    {
        foreach (var finding in evaluation.Findings)
        {
            var message = ProjectPolicyFormatter.Format(finding);
            if (finding.IsWaived)
            {
                console.Info(message);
            }
            else if (finding.IsBlocking)
            {
                console.Error(message);
            }
            else
            {
                console.Warning(message);
            }
        }

        return evaluation.HasBlockingFindings
            ? ManifestOperationResult<bool>.Failure(
                "Project policy blocked the operation. Resolve or waive the reported findings.",
                new PackPlanRejection(PackPlanRejectionKind.PolicyDenied) { Policy = evaluation }
            )
            : ManifestOperationResult<bool>.Success(true);
    }

    public static void Report(CliConsole console, ProjectPolicyEvaluation evaluation)
    {
        _ = Enforce(console, evaluation);
    }
}
