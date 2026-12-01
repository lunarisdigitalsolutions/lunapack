namespace Lunapack.Cli.Policy;

internal sealed record ProjectPolicy
{
    public const int CurrentVersion = 1;

    public string? Enforcement { get; set; }

    public GitRules? Git { get; set; }

    public ScriptRules? Scripts { get; set; }

    public SourceRules? Sources { get; set; }

    public int Version { get; set; }

    public List<Waiver>? Waivers { get; set; }

    internal static class EnforcementModes
    {
        public const string Block = "block";

        public const string Report = "report";
    }

    internal static class RuleCodes
    {
        public const string GitCommitPinRequired = "git-commit-pin-required";

        public const string ScriptModeNotAllowed = "script-mode-not-allowed";

        public const string SourceDenied = "source-denied";

        public const string SourceNotAllowed = "source-not-allowed";

        public static readonly IReadOnlySet<string> All = new HashSet<string>(
            StringComparer.Ordinal
        )
        {
            GitCommitPinRequired,
            ScriptModeNotAllowed,
            SourceDenied,
            SourceNotAllowed,
        };
    }

    internal sealed record GitRules
    {
        public bool? RequireCommitPin { get; set; }
    }

    internal sealed record ScriptRules
    {
        public List<string>? AllowedModes { get; set; }
    }

    internal sealed record SourceRules
    {
        public List<SourceSelector>? Allow { get; set; }

        public List<SourceSelector>? Deny { get; set; }
    }

    internal sealed record SourceSelector
    {
        public string? Path { get; set; }

        public required string Type { get; set; }

        public string? Url { get; set; }
    }

    internal sealed record Waiver
    {
        public string? ExpiresOn { get; set; }

        public string? Reason { get; set; }

        public string? Rule { get; set; }

        public string? Subject { get; set; }
    }
}
