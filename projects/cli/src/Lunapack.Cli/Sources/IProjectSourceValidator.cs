using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal interface IProjectSourceValidator : IProjectSourceCapability
{
    bool IsValidIdentity(ConfiguredSourceIdentity identity);

    void Validate(ProjectConfiguration.Source source, List<string> issues);

    void ValidatePolicySelector(
        ProjectPolicy.SourceSelector selector,
        string collection,
        List<string> issues
    );
}
