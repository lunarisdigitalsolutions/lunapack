using System.Security.Cryptography;

namespace Lunapack.Cli.Packs.ManagedFiles;

internal abstract record PlannedPackUpdateAction(
    string TargetPath,
    string TargetPathRelativeToProject,
    byte[]? ResultingContents
)
{
    /// <summary>
    /// Gets what the action does to target content that LunaPack did not write.
    /// </summary>
    public LocalFileChange LocalChange { get; init; }

    /// <summary>
    /// Gets the project-relative path recorded in the lock file when the target moves.
    /// </summary>
    public string? PreviousTargetPath { get; init; }

    public string? ResultingSha256 =>
        ResultingContents is null ? null : Convert.ToHexString(SHA256.HashData(ResultingContents));
}
