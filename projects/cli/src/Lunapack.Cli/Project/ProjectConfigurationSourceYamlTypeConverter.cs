using System.Globalization;
using Lunapack.Cli.Sources;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

namespace Lunapack.Cli.Project;

internal sealed class ProjectConfigurationSourceYamlTypeConverter : IYamlTypeConverter
{
    private static readonly HashSet<string> _credentialPropertyNames = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "auth",
        "accessToken",
        "clientSecret",
        "credential",
        "credentials",
        "password",
        "refreshToken",
        "secret",
        "token",
    };

    public bool Accepts(Type type) => type == typeof(ProjectConfiguration.Source);

    public object ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
    {
        parser.Consume<MappingStart>();
        return CreateSource(ReadSourceProperties(parser));
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
    {
        emitter.Emit(new MappingStart());
        if (
            value is ProjectConfiguration.Source source
            && source.Kind is not ProjectSourceKind.Unknown
        )
        {
            ProjectSourceSerializationProviders.Yaml.Get(source).Write(emitter, source);
        }
        else
        {
            throw new YamlException($"Unsupported project source type '{value?.GetType().Name}'.");
        }

        emitter.Emit(new MappingEnd());
    }

    private static ProjectSourceProperties ReadSourceProperties(IParser parser)
    {
        string? path = null;
        string? reference = null;
        int? timeoutSeconds = null;
        string? sourceName = null;
        string? sourceType = null;
        string? url = null;
        string? username = null;
        var propertyNames = new HashSet<string>(StringComparer.Ordinal);
        while (!parser.Accept<MappingEnd>(out _))
        {
            var propertyName = parser.Consume<Scalar>().Value;
            if (!propertyNames.Add(propertyName))
            {
                throw new YamlException($"Duplicate project source property '{propertyName}'.");
            }

            if (_credentialPropertyNames.Contains(propertyName))
            {
                throw new YamlException(
                    "Registry credential material must not be stored in project configuration."
                );
            }

            switch (propertyName)
            {
                case "name":
                    sourceName = parser.Consume<Scalar>().Value;
                    break;
                case "path":
                    path = parser.Consume<Scalar>().Value;
                    break;
                case "ref":
                    reference = parser.Consume<Scalar>().Value;
                    break;
                case "timeoutSeconds":
                    timeoutSeconds = ReadTimeoutSeconds(parser);
                    break;
                case "type":
                    sourceType = parser.Consume<Scalar>().Value;
                    break;
                case "url":
                    url = parser.Consume<Scalar>().Value;
                    break;
                case "username":
                    username = parser.Consume<Scalar>().Value;
                    break;
                default:
                    parser.SkipThisAndNestedEvents();
                    break;
            }
        }

        parser.Consume<MappingEnd>();
        return new(path, reference, timeoutSeconds, sourceName, sourceType, url, username);
    }

    private static int ReadTimeoutSeconds(IParser parser)
    {
        if (
            !int.TryParse(
                parser.Consume<Scalar>().Value,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsedTimeoutSeconds
            )
        )
        {
            throw new YamlException("Project source timeoutSeconds must be an integer.");
        }

        return parsedTimeoutSeconds;
    }

    private static ProjectConfiguration.Source CreateSource(ProjectSourceProperties source)
    {
        if (!ProjectSourceKindMap.TryParse(source.Type, out var kind))
        {
            throw new YamlException("Project source type must be 'git', 'local', or 'oci'.");
        }

        return ProjectSourceSerializationProviders.Yaml.Get(kind).Read(source);
    }
}
