namespace Lunapack.Cli.Packs.ManagedFiles;

/// <summary>
/// A locally modified target that an update leaves alone, because its pack content is unchanged.
/// </summary>
internal sealed record KeptManagedFile(ManagedRootOwner Owner, string TargetPathRelativeToProject);
