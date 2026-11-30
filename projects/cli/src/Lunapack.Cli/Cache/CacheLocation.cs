namespace Lunapack.Cli.Cache;

internal sealed record CacheLocation(
    CacheLocationKind Kind,
    string Root,
    string? CoordinationRoot = null
);
