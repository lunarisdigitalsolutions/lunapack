using System.Text.Json;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Lunapack.Cli.Sources.Local;

internal sealed class LocalProjectSourceCodec : IProjectSourceYamlCodec, IProjectSourceJsonCodec
{
    public ProjectSourceKind Kind => ProjectSourceKind.Local;

    public ProjectConfiguration.Source Read(ProjectSourceProperties properties)
    {
        if (properties.Username is not null)
        {
            throw new YamlException("Source username is supported only for OCI sources.");
        }

        if (
            properties.Url is not null
            || properties.Reference is not null
            || properties.TimeoutSeconds is not null
        )
        {
            throw new YamlException(
                "Local sources do not support URL, ref, or timeoutSeconds properties."
            );
        }

        return new ProjectConfiguration.LocalSource
        {
            Name = properties.Name ?? string.Empty,
            Path = properties.Path ?? string.Empty,
        };
    }

    public void Write(IEmitter emitter, ProjectConfiguration.Source source)
    {
        var local = RequireLocal(source);
        Emit(emitter, "name", local.Name);
        Emit(emitter, "type", local.Type);
        Emit(emitter, "path", local.Path);
    }

    public void Write(Utf8JsonWriter writer, ProjectConfiguration.Source source)
    {
        var local = RequireLocal(source);
        writer.WriteString("type", local.Type);
        writer.WriteString("path", local.Path);
    }

    private static ProjectConfiguration.LocalSource RequireLocal(
        ProjectConfiguration.Source source
    ) =>
        source as ProjectConfiguration.LocalSource
        ?? throw new ArgumentException("A local source is required.", nameof(source));

    private static void Emit(IEmitter emitter, string propertyName, string value)
    {
        emitter.Emit(new Scalar(propertyName));
        emitter.Emit(new Scalar(value));
    }
}
