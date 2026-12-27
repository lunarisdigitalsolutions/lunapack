namespace Lunapack.Cli.Packs.ManagedFiles;

/// <summary>
/// A planned target that a managed root of another kind already owns.
/// </summary>
internal sealed record ManagedRootCollision(string TargetPath, ManagedRootOwner Owner)
{
    public string Describe() => $"Target '{TargetPath}' is already managed by {Owner.Describe()}.";
}
