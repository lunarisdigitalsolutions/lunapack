using System.Text;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.ManagedFiles.Strategies;

internal sealed class MergeSectionManagedFileStrategy : IManagedFileStrategy
{
    public string Method => "section";

    public bool IsMerge => true;

    public bool StoresSectionEvidence => true;

    public ManagedFileRemovalKind? RemovalKind => ManagedFileRemovalKind.RemoveSection;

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
            var sourceLines = ManagedFileText.ReadLines(sourceText);
            if (sourceLines.Count < 2)
            {
                return ManifestOperationResult<PlannedPackUpdateAction>.Failure(
                    "Section merge requires distinct first and last source marker lines."
                );
            }

            var targetLines = ManagedFileText.ReadLines(targetText);
            var firstMarkerIndexes = FindMarkerIndexes(targetLines, sourceLines[0]);
            var lastMarkerIndexes = FindMarkerIndexes(targetLines, sourceLines[^1]);
            if (firstMarkerIndexes.Count == 0 && lastMarkerIndexes.Count == 0)
            {
                targetLines.AddRange(sourceLines);
                return Success(
                    managedFile,
                    previousManagedFile,
                    ManagedFileText.CreateContents(
                        targetLines,
                        ManagedFileText.HasTrailingNewline(targetText)
                            || ManagedFileText.HasTrailingNewline(sourceText)
                    )
                );
            }

            var markersAreIncompleteOrAmbiguous =
                firstMarkerIndexes.Count != 1
                || lastMarkerIndexes.Count != 1
                || firstMarkerIndexes[0] >= lastMarkerIndexes[0];
            if (markersAreIncompleteOrAmbiguous)
            {
                return ManifestOperationResult<PlannedPackUpdateAction>.Failure(
                    "Section merge markers are incomplete or ambiguous."
                );
            }

            var firstMarkerIndex = firstMarkerIndexes[0];
            targetLines.RemoveRange(firstMarkerIndex, lastMarkerIndexes[0] - firstMarkerIndex + 1);
            targetLines.InsertRange(firstMarkerIndex, sourceLines);
            return Success(
                managedFile,
                previousManagedFile,
                ManagedFileText.CreateContents(
                    targetLines,
                    ManagedFileText.HasTrailingNewline(targetText)
                        || ManagedFileText.HasTrailingNewline(sourceText)
                )
            );
        }
        catch (DecoderFallbackException exception)
        {
            return ManifestOperationResult<PlannedPackUpdateAction>.Failure(
                $"Section merge requires UTF-8 text: {exception.Message}"
            );
        }
    }

    internal static ManifestOperationResult<byte[]> RemoveSection(
        byte[] targetContents,
        string? encodedSectionContents
    )
    {
        var sectionLines = DecodeSectionLines(encodedSectionContents);
        if (sectionLines.Value is not { } markers)
        {
            return ManifestOperationResult<byte[]>.Failure(
                sectionLines.Error ?? "Managed section content is unavailable in the lock file."
            );
        }

        try
        {
            return RemoveSectionFromText(ManagedFileText.Decode(targetContents), markers);
        }
        catch (DecoderFallbackException exception)
        {
            return ManifestOperationResult<byte[]>.Failure(
                $"Managed section cannot be removed: {exception.Message}"
            );
        }
    }

    private static ManifestOperationResult<List<string>> DecodeSectionLines(
        string? encodedSectionContents
    )
    {
        if (encodedSectionContents is null)
        {
            return ManifestOperationResult<List<string>>.Failure(
                "Managed section content is unavailable in the lock file."
            );
        }

        try
        {
            var sectionLines = ManagedFileText.ReadLines(
                ManagedFileText.Decode(Convert.FromBase64String(encodedSectionContents))
            );
            return sectionLines.Count < 2
                ? ManifestOperationResult<List<string>>.Failure(
                    "Managed section requires distinct first and last marker lines."
                )
                : ManifestOperationResult<List<string>>.Success(sectionLines);
        }
        catch (Exception exception) when (exception is DecoderFallbackException or FormatException)
        {
            return ManifestOperationResult<List<string>>.Failure(
                $"Managed section cannot be decoded: {exception.Message}"
            );
        }
    }

    private static ManifestOperationResult<byte[]> RemoveSectionFromText(
        string targetText,
        List<string> sectionLines
    )
    {
        var targetLines = ManagedFileText.ReadLines(targetText);
        var firstMarkerIndexes = FindMarkerIndexes(targetLines, sectionLines[0]);
        var lastMarkerIndexes = FindMarkerIndexes(targetLines, sectionLines[^1]);
        var markersAreIncompleteOrAmbiguous =
            firstMarkerIndexes.Count != 1
            || lastMarkerIndexes.Count != 1
            || firstMarkerIndexes[0] >= lastMarkerIndexes[0];
        if (markersAreIncompleteOrAmbiguous)
        {
            return ManifestOperationResult<byte[]>.Failure(
                "Managed section markers are incomplete or ambiguous."
            );
        }

        targetLines.RemoveRange(
            firstMarkerIndexes[0],
            lastMarkerIndexes[0] - firstMarkerIndexes[0] + 1
        );
        var newLine = targetText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var updatedText = string.Join(newLine, targetLines);
        if (targetText.EndsWith('\n') && targetLines.Count > 0)
        {
            updatedText += newLine;
        }

        return ManifestOperationResult<byte[]>.Success(
            ManagedFileText.Encoding.GetBytes(updatedText)
        );
    }

    private static ManifestOperationResult<PlannedPackUpdateAction> Success(
        PlannedManagedFile managedFile,
        ProjectLockFile.ManagedFile? previousManagedFile,
        byte[] contents
    ) =>
        ManifestOperationResult<PlannedPackUpdateAction>.Success(
            new MergeSectionManagedFileUpdateAction(managedFile, previousManagedFile, contents)
        );

    private static List<int> FindMarkerIndexes(IReadOnlyList<string> lines, string marker) =>
        [
            .. lines
                .Select((line, index) => (line, index))
                .Where(item => string.Equals(item.line, marker, StringComparison.Ordinal))
                .Select(item => item.index),
        ];
}
