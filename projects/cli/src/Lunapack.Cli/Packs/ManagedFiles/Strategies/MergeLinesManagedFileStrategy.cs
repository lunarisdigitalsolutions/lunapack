using System.Text;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.ManagedFiles.Strategies;

internal sealed class MergeLinesManagedFileStrategy : IManagedFileStrategy
{
    public string Method => "lines";

    public bool IsMerge => true;

    public bool StoresSectionEvidence => false;

    public ManagedFileRemovalKind? RemovalKind => null;

    public string Type => "merge";

    public ManifestOperationResult<PlannedPackUpdateAction> CreateUpdateAction(
        PlannedManagedFile managedFile,
        ProjectLockFile.ManagedFile? previousManagedFile,
        byte[] targetContents,
        Func<string, string> createBackupPath
    )
    {
        try
        {
            var targetText = ManagedFileText.Decode(targetContents);
            var sourceText = ManagedFileText.Decode(managedFile.Contents);
            var targetLines = ManagedFileText.ReadLines(targetText);
            var sourceLines = ManagedFileText.ReadLines(sourceText);
            var knownLines = new HashSet<string>(targetLines, StringComparer.Ordinal);
            foreach (var sourceLine in sourceLines)
            {
                if (knownLines.Add(sourceLine))
                {
                    targetLines.Add(sourceLine);
                }
            }

            var contents = ManagedFileText.CreateContents(
                targetLines,
                ManagedFileText.HasTrailingNewline(targetText)
                    || ManagedFileText.HasTrailingNewline(sourceText)
            );
            return ManifestOperationResult<PlannedPackUpdateAction>.Success(
                new MergeLinesManagedFileUpdateAction(managedFile, previousManagedFile, contents)
            );
        }
        catch (DecoderFallbackException exception)
        {
            return ManifestOperationResult<PlannedPackUpdateAction>.Failure(
                $"Line merge requires UTF-8 text: {exception.Message}"
            );
        }
    }
}
