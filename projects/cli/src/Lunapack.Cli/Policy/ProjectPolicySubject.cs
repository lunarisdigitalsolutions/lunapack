using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Policy;

internal static class ProjectPolicySubject
{
    public static bool IsCanonical(string rule, string subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return false;
        }

        return rule switch
        {
            ProjectPolicy.RuleCodes.SourceDenied or ProjectPolicy.RuleCodes.SourceNotAllowed =>
                IsCanonicalLocation(subject),
            ProjectPolicy.RuleCodes.GitCommitPinRequired => IsCanonicalGitLocation(subject),
            ProjectPolicy.RuleCodes.ScriptModeNotAllowed => subject
                is "script-mode:prompt"
                    or "script-mode:run"
                    or "script-mode:skip",
            _ => false,
        };
    }

    private static bool IsCanonicalLocation(string subject)
    {
        var separator = subject.IndexOf(':');
        if (separator <= 0)
        {
            return false;
        }

        return ProjectSourceKindMap.TryParse(subject[..separator], out var kind)
            && ProjectSourcePolicyProviders.Default.Get(kind).IsCanonicalSubject(subject);
    }

    private static bool IsCanonicalGitLocation(string subject) =>
        ProjectSourcePolicyProviders.Default.Get(ProjectSourceKind.Git).IsCanonicalSubject(subject);
}
