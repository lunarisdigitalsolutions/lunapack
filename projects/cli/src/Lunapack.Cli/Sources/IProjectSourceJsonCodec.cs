using System.Text.Json;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal interface IProjectSourceJsonCodec : IProjectSourceCapability
{
    void Write(Utf8JsonWriter writer, ProjectConfiguration.Source source);
}
