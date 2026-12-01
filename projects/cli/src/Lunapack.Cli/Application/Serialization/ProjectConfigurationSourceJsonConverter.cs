using System.Text.Json;
using System.Text.Json.Serialization;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Application.Serialization;

internal sealed class ProjectConfigurationSourceJsonConverter
    : JsonConverter<ProjectConfiguration.Source>
{
    public override ProjectConfiguration.Source Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    ) => throw new NotSupportedException("Project sources are read from YAML.");

    public override void Write(
        Utf8JsonWriter writer,
        ProjectConfiguration.Source source,
        JsonSerializerOptions options
    )
    {
        writer.WriteStartObject();
        if (source.Kind is ProjectSourceKind.Unknown)
        {
            throw new JsonException($"Unsupported project source type '{source.GetType().Name}'.");
        }

        ProjectSourceSerializationProviders.Json.Get(source).Write(writer, source);
        writer.WriteEndObject();
    }
}
