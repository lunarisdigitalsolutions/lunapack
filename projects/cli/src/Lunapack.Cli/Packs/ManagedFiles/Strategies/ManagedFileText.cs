using System.Text;

namespace Lunapack.Cli.Packs.ManagedFiles.Strategies;

internal static class ManagedFileText
{
    internal static UTF8Encoding Encoding { get; } = new(false, true);

    internal static byte[] CreateContents(IReadOnlyList<string> lines, bool trailingNewline)
    {
        var contents = string.Join("\n", lines);
        if (trailingNewline && contents.Length > 0)
        {
            contents += '\n';
        }

        return Encoding.GetBytes(contents);
    }

    internal static string Decode(byte[] contents) => Encoding.GetString(contents);

    internal static bool HasTrailingNewline(string contents) =>
        contents.EndsWith('\n') || contents.EndsWith('\r');

    internal static List<string> ReadLines(string contents)
    {
        var normalized = contents
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
        var lines = normalized.Split('\n', StringSplitOptions.None).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }
}
