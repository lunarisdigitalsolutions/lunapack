namespace Lunapack.Cli.Packs.ManagedFiles;

/// <summary>
/// What a planned action does to target content that LunaPack did not write.
/// </summary>
internal enum LocalFileChange
{
    /// <summary>The target has no such content.</summary>
    None,
    Overwritten,
    Deleted,

    /// <summary>The content is an input of the merge, which can still replace parts of it.</summary>
    Merged,
    BackedUp,
    Preserved,
}
