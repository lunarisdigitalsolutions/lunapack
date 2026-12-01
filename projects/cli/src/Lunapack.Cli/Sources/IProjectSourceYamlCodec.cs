using Lunapack.Cli.Project;
using YamlDotNet.Core;

namespace Lunapack.Cli.Sources;

internal interface IProjectSourceYamlCodec : IProjectSourceCapability
{
    ProjectConfiguration.Source Read(ProjectSourceProperties properties);

    void Write(IEmitter emitter, ProjectConfiguration.Source source);
}
