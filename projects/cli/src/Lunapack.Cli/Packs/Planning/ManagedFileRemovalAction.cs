namespace Lunapack.Cli.Packs.Planning;

internal enum ManagedFileRemovalAction
{
    Delete,
    RemoveSection,

    /// <summary>The file stays, because other packs use it or its content was merged.</summary>
    Retain,

    /// <summary>The file is already missing, so only its lock entry is removed.</summary>
    Forget,
}
