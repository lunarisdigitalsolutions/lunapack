using System.Globalization;
using System.Text;

namespace Lunapack.Cli.Packs.PatchExport;

internal static class UnifiedPackPatch
{
    private const int ContextLines = 3;
    private const int MaxEditDistance = 2_000;
    private const int MaxLineComparisons = 4_000_000;
    private static readonly UTF8Encoding _utf8 = new(false, true);

    public static string? DecodeText(byte[] contents)
    {
        try
        {
            var text = _utf8.GetString(contents);
            return text.Any(value => char.IsControl(value) && value is not ('\t' or '\r' or '\n'))
                ? null
                : text;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    public static bool TryWrite(
        TextWriter output,
        string path,
        string provenance,
        string baseline,
        string edited
    )
    {
        var oldLines = SplitLines(baseline);
        var newLines = SplitLines(edited);
        if (FindChanges(oldLines, newLines) is not { } changes)
        {
            return false;
        }

        var oldPath = QuotePath("a/" + path);
        var newPath = QuotePath("b/" + path);
        output.Write(provenance);
        output.Write($"diff --git {oldPath} {newPath}\n--- {oldPath}\n+++ {newPath}\n");

        for (var start = 0; start < changes.Count; )
        {
            var end = start + 1;
            while (
                end < changes.Count
                && changes[end].OldLine - changes[end - 1].OldEnd <= 2 * ContextLines
            )
            {
                end++;
            }

            WriteHunk(output, oldLines, newLines, changes.GetRange(start, end - start));
            start = end;
        }

        return true;
    }

    private static void WriteHunk(
        TextWriter output,
        List<string> oldLines,
        List<string> newLines,
        List<Change> changes
    )
    {
        var leadingContext = Math.Min(ContextLines, changes[0].OldLine);
        var trailingContext = Math.Min(ContextLines, oldLines.Count - changes[^1].OldEnd);
        var oldStart = changes[0].OldLine - leadingContext;
        var newStart = changes[0].NewLine - leadingContext;
        var oldEnd = changes[^1].OldEnd + trailingContext;
        var newEnd = changes[^1].NewEnd + trailingContext;
        var oldRange = FormatRange(oldStart, oldEnd - oldStart);
        var newRange = FormatRange(newStart, newEnd - newStart);
        output.Write($"@@ -{oldRange} +{newRange} @@\n");

        var oldLine = oldStart;
        foreach (var change in changes)
        {
            WriteLines(output, ' ', oldLines, oldLine, change.OldLine);
            WriteLines(output, '-', oldLines, change.OldLine, change.OldEnd);
            WriteLines(output, '+', newLines, change.NewLine, change.NewEnd);
            oldLine = change.OldEnd;
        }

        WriteLines(output, ' ', oldLines, oldLine, oldEnd);
    }

    private static void WriteLines(
        TextWriter output,
        char prefix,
        List<string> lines,
        int start,
        int end
    )
    {
        for (var line = start; line < end; line++)
        {
            output.Write(prefix);
            output.Write(lines[line]);
            if (!lines[line].EndsWith('\n'))
            {
                output.Write("\n\\ No newline at end of file\n");
            }
        }
    }

    private static string FormatRange(int start, int count) =>
        string.Create(CultureInfo.InvariantCulture, $"{(count == 0 ? start : start + 1)},{count}");

    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        while (start < text.Length)
        {
            var newline = text.IndexOf('\n', start);
            var end = newline < 0 ? text.Length : newline + 1;
            lines.Add(text[start..end]);
            start = end;
        }

        return lines;
    }

    // Myers' shortest edit script. Keep only the reachable diagonals at each depth and
    // stop before a highly divergent file can exhaust memory or comparison work.
    private static List<Change>? FindChanges(List<string> oldLines, List<string> newLines)
    {
        var trace = new List<int[]>();
        var comparisons = 0;
        var maxDepth = Math.Min(MaxEditDistance, oldLines.Count + newLines.Count);
        for (var depth = 0; depth <= maxDepth; depth++)
        {
            var frontier = new int[depth + 1];
            for (var slot = 0; slot <= depth; slot++)
            {
                var diagonal = (2 * slot) - depth;
                var oldLine = depth == 0 ? 0 : GetStep(trace[^1], slot).OldLine;
                var newLine = oldLine - diagonal;
                while (oldLine < oldLines.Count && newLine < newLines.Count)
                {
                    if (++comparisons > MaxLineComparisons)
                    {
                        return null;
                    }

                    if (
                        !string.Equals(
                            oldLines[oldLine],
                            newLines[newLine],
                            StringComparison.Ordinal
                        )
                    )
                    {
                        break;
                    }

                    oldLine++;
                    newLine++;
                }

                if (oldLine >= oldLines.Count && newLine >= newLines.Count)
                {
                    return Backtrack(trace, oldLines.Count, newLines.Count);
                }

                frontier[slot] = oldLine;
            }

            trace.Add(frontier);
        }

        return null;
    }

    private static List<Change> Backtrack(List<int[]> trace, int oldLine, int newLine)
    {
        var changes = new List<Change>();
        for (var depth = trace.Count; depth > 0; depth--)
        {
            var slot = (oldLine - newLine + depth) / 2;
            var step = GetStep(trace[depth - 1], slot);
            var newStart = step.OldLine - ((2 * slot) - depth);
            var change = step.Insertion
                ? new Change(step.OldLine, newStart - 1, step.OldLine, newStart)
                : new Change(step.OldLine - 1, newStart, step.OldLine, newStart);
            if (
                changes.Count > 0
                && changes[^1].OldLine == change.OldEnd
                && changes[^1].NewLine == change.NewEnd
            )
            {
                changes[^1] = changes[^1] with
                {
                    OldLine = change.OldLine,
                    NewLine = change.NewLine,
                };
            }
            else
            {
                changes.Add(change);
            }

            (oldLine, newLine) = (change.OldLine, change.NewLine);
        }

        changes.Reverse();
        return changes;
    }

    private static (int OldLine, bool Insertion) GetStep(int[] previous, int slot)
    {
        var insertion =
            slot == 0 || (slot < previous.Length && previous[slot - 1] < previous[slot]);
        return insertion ? (previous[slot], true) : (previous[slot - 1] + 1, false);
    }

    private static string QuotePath(string path)
    {
        var quoted = new StringBuilder("\"");
        foreach (var value in _utf8.GetBytes(path))
        {
            if (value is (byte)'"' or (byte)'\\')
            {
                quoted.Append('\\').Append((char)value);
            }
            else if (value is >= 32 and <= 126)
            {
                quoted.Append((char)value);
            }
            else
            {
                quoted.Append('\\').Append(Convert.ToString(value, 8).PadLeft(3, '0'));
            }
        }

        return quoted.Append('"').ToString();
    }

    private sealed record Change(int OldLine, int NewLine, int OldEnd, int NewEnd);
}
