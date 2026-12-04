namespace Lunapack.Cli.Cache.PackContent;

internal sealed record PackContentCacheVerification(
    PackContentCacheMetadata Metadata,
    PackContentIntegrityManifest Manifest,
    string EntryPath
);
