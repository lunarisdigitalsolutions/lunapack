using Lunapack.Cli.Packs.ManagedFiles.Strategies;

namespace Lunapack.Cli.Packs.ManagedFiles;

internal static class ManagedFileStrategies
{
    public static ManagedFileStrategyRegistry Default { get; } =
        new([
            new CopyOverwriteManagedFileStrategy(),
            new CopyFailIfExistsManagedFileStrategy(),
            new CopySkipIfExistsManagedFileStrategy(),
            new CopyBackupAndOverwriteManagedFileStrategy(),
            new MergeLinesManagedFileStrategy(),
            new MergeSectionManagedFileStrategy(),
            new MergeJsonManagedFileStrategy(),
        ]);
}
