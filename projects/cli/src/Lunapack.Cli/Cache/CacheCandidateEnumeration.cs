namespace Lunapack.Cli.Cache;

internal sealed record CacheCandidateEnumeration(
    IReadOnlyList<string> Paths,
    int UnmanagedCount,
    IReadOnlyList<string> Errors
);
