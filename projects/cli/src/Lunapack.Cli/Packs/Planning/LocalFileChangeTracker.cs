using System.IO.Abstractions;
using System.Security.Cryptography;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// Finds targets whose content LunaPack did not write. A recorded target is compared with the
/// digests in the lock file, and an unrecorded one with the content that a pack plans for it.
/// </summary>
internal sealed class LocalFileChangeTracker(
    IFileSystem fileSystem,
    IEnumerable<ProjectLockFile.ManagedFile> recordedFiles
)
{
    private readonly ILookup<string, string> _recordedDigests = recordedFiles.ToLookup(
        file => ProjectPath.Normalize(file.TargetPath),
        file => file.Sha256,
        ProjectPath.ProjectRelativePathComparer(fileSystem)
    );

    // Several packs can merge into one target. Only the first of them sees the file on disk.
    private readonly Dictionary<string, bool> _changedTargets = new(
        ProjectPath.ProjectRelativePathComparer(fileSystem)
    );

    private readonly List<KeptManagedFile> _keptFiles = [];

    public IReadOnlyList<KeptManagedFile> KeptFiles => _keptFiles;

    /// <summary>
    /// Compares a target with what LunaPack wrote, unless another pack already did.
    /// </summary>
    public void Observe(string targetPath, byte[]? contents, byte[] plannedContents) =>
        _ = _changedTargets.TryAdd(
            targetPath,
            !_changedTargets.ContainsKey(targetPath)
                && contents is not null
                && DiffersFromWritten(targetPath, contents, plannedContents)
        );

    public void KeepIfChanged(string targetPath, PlannedManagedFile managedFile)
    {
        if (_changedTargets[targetPath])
        {
            _keptFiles.Add(
                new KeptManagedFile(
                    new ManagedRootOwner(
                        ManagedRootKind.Pack,
                        managedFile.Pack.Manifest.Id,
                        managedFile.Pack.Manifest.Version
                    ),
                    managedFile.TargetPathRelativeToProject
                )
            );
        }
    }

    /// <param name="relocatedFile">The lock entry when the target moves, otherwise null.</param>
    public PlannedPackUpdateAction Describe(
        PlannedPackUpdateAction action,
        string targetPath,
        byte[]? contents,
        ProjectLockFile.ManagedFile? relocatedFile
    ) =>
        action with
        {
            LocalChange = _changedTargets[targetPath]
                ? GetLocalChange(action, contents)
                : LocalFileChange.None,
            PreviousTargetPath = relocatedFile is null
                ? null
                : ProjectPath.Normalize(relocatedFile.TargetPath),
        };

    private static LocalFileChange GetLocalChange(
        PlannedPackUpdateAction action,
        byte[]? contents
    ) =>
        action switch
        {
            CopyManagedFileUpdateAction when Equals(action.ResultingContents, contents) =>
                LocalFileChange.None,
            CopyManagedFileUpdateAction => LocalFileChange.Overwritten,
            BackupAndCopyManagedFileUpdateAction => LocalFileChange.BackedUp,
            MergeJsonManagedFileUpdateAction
            or MergeLinesManagedFileUpdateAction
            or MergeSectionManagedFileUpdateAction => LocalFileChange.Merged,
            SkipManagedFileUpdateAction => LocalFileChange.Preserved,
            _ => LocalFileChange.None,
        };

    private static bool Equals(byte[]? first, byte[]? second) =>
        first is not null && second is not null && first.AsSpan().SequenceEqual(second);

    private bool DiffersFromWritten(string targetPath, byte[] contents, byte[] plannedContents)
    {
        if (!_recordedDigests.Contains(targetPath))
        {
            return !Equals(contents, plannedContents);
        }

        var digest = Convert.ToHexString(SHA256.HashData(contents));
        return _recordedDigests[targetPath]
            .Any(recorded => !string.Equals(recorded, digest, StringComparison.OrdinalIgnoreCase));
    }
}
