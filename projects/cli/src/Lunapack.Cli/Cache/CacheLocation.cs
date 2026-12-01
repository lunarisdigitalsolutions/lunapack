namespace Lunapack.Cli.Cache;

internal sealed record CacheLocation(
    CacheLocationKind Kind,
    string Root,
    string? CoordinationRoot = null,
    string? CoordinationSecurityRoot = null,
    bool RejectRootAliases = false
);
