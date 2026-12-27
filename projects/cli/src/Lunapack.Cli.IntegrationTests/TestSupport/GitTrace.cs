using System.Text.Json;

namespace Lunapack.Cli.IntegrationTests;

/// <summary>
/// Records the arguments of every Git process that a CLI process starts.
/// </summary>
internal sealed class GitTrace : IDisposable
{
    // Git writes one event file for each process when this variable names a directory.
    private const string TraceVariable = "GIT_TRACE2_EVENT";

    private readonly TestWorkspace _directory = new();

    public IReadOnlyDictionary<string, string?> Environment =>
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [TraceVariable] = _directory.Path,
        };

    public IReadOnlyList<List<string>> ReadCommands() =>
        [
            .. Directory
                .EnumerateFiles(_directory.Path)
                .SelectMany(File.ReadLines)
                .Select(ReadStartArguments)
                .OfType<List<string>>(),
        ];

    public void Dispose() => _directory.Dispose();

    private static List<string>? ReadStartArguments(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        return root.GetProperty("event").ValueEquals("start")
            ? [.. root.GetProperty("argv").EnumerateArray().Select(value => value.GetString()!)]
            : null;
    }
}
