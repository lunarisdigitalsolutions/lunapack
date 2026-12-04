namespace Lunapack.Cli.Cache.PackContent;

internal sealed record PackContentCacheEntryInspection(
    PackContentCacheProvider Provider,
    int? FormatVersion,
    string? Identity,
    PackContentCacheValidationState ValidationState,
    string? Error = null
);
