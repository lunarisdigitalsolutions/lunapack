namespace Lunapack.Cli.Policy;

internal sealed record ProjectPolicyEvaluation(
    string Enforcement,
    IReadOnlyList<ProjectPolicyFinding> Findings
)
{
    public bool HasBlockingFindings => Findings.Any(finding => finding.IsBlocking);

    public static ProjectPolicyEvaluation Empty => new(ProjectPolicy.EnforcementModes.Report, []);

    public static ProjectPolicyEvaluation Combine(params ProjectPolicyEvaluation[] evaluations)
    {
        var nonempty = evaluations.Where(evaluation => evaluation.Findings.Count > 0).ToArray();
        if (nonempty.Length == 0)
        {
            return Empty;
        }

        var bySubject = new SortedDictionary<string, ProjectPolicyFinding>(StringComparer.Ordinal);
        foreach (var finding in nonempty.SelectMany(evaluation => evaluation.Findings))
        {
            var key = $"{finding.Rule}\0{finding.Subject}";
            if (
                !bySubject.TryGetValue(key, out var current)
                || string.Compare(finding.Origin, current.Origin, StringComparison.Ordinal) < 0
            )
            {
                bySubject[key] = finding;
            }
        }

        return new ProjectPolicyEvaluation(
            nonempty.Any(evaluation =>
                string.Equals(
                    evaluation.Enforcement,
                    ProjectPolicy.EnforcementModes.Block,
                    StringComparison.Ordinal
                )
            )
                ? ProjectPolicy.EnforcementModes.Block
                : ProjectPolicy.EnforcementModes.Report,
            [.. bySubject.Values]
        );
    }
}
