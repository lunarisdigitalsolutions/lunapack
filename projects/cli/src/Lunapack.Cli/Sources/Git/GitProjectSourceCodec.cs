using System.Globalization;
using System.Text.Json;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitProjectSourceCodec : IProjectSourceYamlCodec, IProjectSourceJsonCodec
{
    public ProjectSourceKind Kind => ProjectSourceKind.Git;

    public ProjectConfiguration.Source Read(ProjectSourceProperties properties)
    {
        if (properties.Username is not null)
        {
            throw new YamlException("Source username is supported only for OCI sources.");
        }

        return new ProjectConfiguration.GitSource
        {
            Name = properties.Name ?? string.Empty,
            Path = properties.Path,
            Ref = properties.Reference,
            TimeoutSeconds = properties.TimeoutSeconds,
            Url = properties.Url ?? string.Empty,
        };
    }

    public void Write(IEmitter emitter, ProjectConfiguration.Source source)
    {
        var git = RequireGit(source);
        Emit(emitter, "name", git.Name);
        Emit(emitter, "type", git.Type);
        Emit(emitter, "url", git.Url);
        EmitOptional(emitter, "ref", git.Ref);
        EmitOptional(emitter, "path", git.Path);
        if (git.TimeoutSeconds is { } timeoutSeconds)
        {
            Emit(emitter, "timeoutSeconds", timeoutSeconds.ToString(CultureInfo.InvariantCulture));
        }
    }

    public void Write(Utf8JsonWriter writer, ProjectConfiguration.Source source)
    {
        var git = RequireGit(source);
        writer.WriteString("type", git.Type);
        writer.WriteString("url", git.Url);
        WriteOptionalString(writer, "ref", git.Ref);
        WriteOptionalString(writer, "path", git.Path);
        if (git.TimeoutSeconds is { } timeoutSeconds)
        {
            writer.WriteNumber("timeoutSeconds", timeoutSeconds);
        }
    }

    private static ProjectConfiguration.GitSource RequireGit(ProjectConfiguration.Source source) =>
        source as ProjectConfiguration.GitSource
        ?? throw new ArgumentException("A Git source is required.", nameof(source));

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
