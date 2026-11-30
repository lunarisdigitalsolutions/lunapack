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
            ProjectPolicy.RuleCodes.GitCommitPinRequired => IsCanonicalPinnedSource(subject),
            ProjectPolicy.RuleCodes.ScriptModeNotAllowed => subject
                is "script-mode:prompt"
                    or "script-mode:run"
                    or "script-mode:skip",
            _ => false,
        };
    }

    private static bool IsCanonicalLocation(string subject)
    {
        if (subject.StartsWith("local:", StringComparison.Ordinal))
        {
            return subject.Length > "local:".Length;
        }

        if (
            !subject.StartsWith("git:", StringComparison.Ordinal)
            && !subject.StartsWith("oci:", StringComparison.Ordinal)
        )
        {
            return false;
        }

        var separator = subject.IndexOf('#', StringComparison.Ordinal);
        var prefixLength = subject.StartsWith("git:", StringComparison.Ordinal)
            ? "git:".Length
            : "oci:".Length;
        return separator > prefixLength
            && subject.Length > separator + 1
            && subject[separator + 1] == '/'
            && subject.IndexOf('#', separator + 1) < 0;
    }

    private static bool IsCanonicalPinnedSource(string subject)
    {
        const string prefix = "git:";
        if (!subject.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var pathSeparator = subject.IndexOf('#', prefix.Length);
        var referenceSeparator = subject.LastIndexOf('@', pathSeparator);
        return pathSeparator > prefix.Length
            && referenceSeparator > prefix.Length
            && referenceSeparator < pathSeparator - 1
            && subject.Length > pathSeparator + 1
            && subject[pathSeparator + 1] == '/'
            && subject.IndexOf('#', pathSeparator + 1) < 0;
    }
}
