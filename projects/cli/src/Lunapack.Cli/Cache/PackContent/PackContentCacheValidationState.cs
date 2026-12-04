namespace Lunapack.Cli.Cache.PackContent;

internal enum PackContentCacheValidationState
{
    Valid,
    Corrupt,
    Unsafe,
    ResourceLimit,
    Stage,
    Quarantine,
}
