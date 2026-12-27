using YamlDotNet.RepresentationModel;

namespace Lunapack.Cli.IntegrationTests;

/// <summary>
/// The parts of the project state that a lifecycle plan describes.
/// </summary>
/// <param name="RequestedPacks">The IDs of the packs that <c>lunapack.yml</c> names.</param>
/// <param name="Sources">The names of the configured sources.</param>
/// <param name="InstalledPacks">The version of each pack in the lock file.</param>
internal sealed record ProjectStateSnapshot(
    SortedSet<string> RequestedPacks,
    SortedSet<string> Sources,
    SortedDictionary<string, string> InstalledPacks
)
{
    public static ProjectStateSnapshot Read(string directory)
    {
        var configuration = ReadDocument(Path.Combine(directory, "lunapack.yml"));
        var lockFile = ReadDocument(Path.Combine(directory, "lunapack-lock.yml"));
        return new(
            new(ReadEntries(configuration, "packs").Select(Id), StringComparer.Ordinal),
            new(
                ReadEntries(configuration, "sources").Select(source => Value(source, "name")),
                StringComparer.Ordinal
            ),
            new(
                ReadEntries(lockFile, "packs")
                    .ToDictionary(Id, pack => Value(pack, "version"), StringComparer.Ordinal),
                StringComparer.Ordinal
            )
        );
    }

    public string Format() =>
        string.Join(
            '\n',
            [
                .. RequestedPacks.Select(id => $"requested {id}"),
                .. Sources.Select(name => $"source {name}"),
                .. InstalledPacks.Select(pack => $"installed {pack.Key}@{pack.Value}"),
            ]
        );

    private static string Id(YamlNode pack) => Value(pack, "id");

    private static string Value(YamlNode entry, string key) =>
        ((YamlScalarNode)entry[key]).Value
        ?? throw new InvalidOperationException($"A project state entry must have '{key}'.");

    private static YamlSequenceNode ReadEntries(YamlMappingNode document, string key) =>
        document.Children.TryGetValue(key, out var entries) && entries is YamlSequenceNode sequence
            ? sequence
            : [];

    private static YamlMappingNode ReadDocument(string path)
    {
        using var reader = new StreamReader(path);
        var stream = new YamlStream();
        stream.Load(reader);
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }
}
