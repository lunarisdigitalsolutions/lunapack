using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Lunapack.Cli.Packs.Manifest;

internal static class PackManifestYamlValidator
{
    public static string? Validate(string contents)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(contents));
        if (
            stream.Documents.Count != 1
            || stream.Documents[0].RootNode is not YamlMappingNode root
            || !root.Children.TryGetValue(new YamlScalarNode("managedFiles"), out var files)
            || files is not YamlSequenceNode sequence
        )
        {
            return null;
        }

        foreach (var item in sequence.Children)
        {
            if (
                item is YamlMappingNode mapping
                && mapping.Children.TryGetValue(new YamlScalarNode("templateFormat"), out var value)
                && value is YamlScalarNode scalar
                && (
                    string.Equals(
                        scalar.Tag.ToString(),
                        "tag:yaml.org,2002:null",
                        StringComparison.Ordinal
                    )
                    || (
                        scalar.Style == ScalarStyle.Plain
                        && scalar.Value is null or "" or "~" or "null" or "Null" or "NULL"
                    )
                )
            )
            {
                return "Invalid pack.yml:\n  $.managedFiles: templateFormat must be 'json'.";
            }
        }

        return null;
    }
}
