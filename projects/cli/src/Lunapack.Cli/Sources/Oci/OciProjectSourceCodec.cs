using System.Text.Json;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciProjectSourceCodec : IProjectSourceYamlCodec, IProjectSourceJsonCodec
{
    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public ProjectConfiguration.Source Read(ProjectSourceProperties properties)
    {
        if (properties.Reference is not null || properties.TimeoutSeconds is not null)
        {
            throw new YamlException(
                "OCI sources do not support Git ref or timeoutSeconds properties."
            );
        }

        return new ProjectConfiguration.OciSource
        {
            Name = properties.Name ?? string.Empty,
            Path = properties.Path,
            Url = properties.Url ?? string.Empty,
            Username = properties.Username,
        };
    }

    public void Write(IEmitter emitter, ProjectConfiguration.Source source)
    {
        var oci = RequireOci(source);
        Emit(emitter, "name", oci.Name);
        Emit(emitter, "type", oci.Type);
        Emit(emitter, "url", oci.Url);
        EmitOptional(emitter, "path", oci.Path);
        EmitOptional(emitter, "username", oci.Username);
    }

    public void Write(Utf8JsonWriter writer, ProjectConfiguration.Source source)
    {
        var oci = RequireOci(source);
        writer.WriteString("type", oci.Type);
        writer.WriteString("url", oci.Url);
        WriteOptionalString(writer, "path", oci.Path);
        WriteOptionalString(writer, "username", oci.Username);
    }

    private static ProjectConfiguration.OciSource RequireOci(ProjectConfiguration.Source source) =>
        source as ProjectConfiguration.OciSource
        ?? throw new ArgumentException("An OCI source is required.", nameof(source));

    private static void Emit(IEmitter emitter, string propertyName, string value)
    {
        emitter.Emit(new Scalar(propertyName));
        emitter.Emit(new Scalar(value));
    }

    private static void EmitOptional(IEmitter emitter, string propertyName, string? value)
    {
        if (value is not null)
        {
            Emit(emitter, propertyName, value);
        }
    }

    private static void WriteOptionalString(
        Utf8JsonWriter writer,
        string propertyName,
        string? value
    )
    {
        if (value is not null)
        {
            writer.WriteString(propertyName, value);
        }
    }
}
