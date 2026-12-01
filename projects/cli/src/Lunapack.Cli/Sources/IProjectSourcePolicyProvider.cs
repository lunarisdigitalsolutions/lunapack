using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal interface IProjectSourcePolicyProvider : IProjectSourceCapability
{
    ManifestOperationResult<ProjectPolicySource> Create(
        ProjectConfiguration.Source source,
        string origin,
        string? effectiveRef
    );

    ManifestOperationResult<ProjectPolicySource> Create(
        ConfiguredSourceIdentity identity,
        string origin,
        string? effectiveRef
    );

    string FormatLocation(ProjectPolicySource source);

    bool IsCanonicalSubject(string subject);

    ProjectPolicy.SourceSelector NormalizeStoredSelector(ProjectPolicy.SourceSelector selector);

    ManifestOperationResult<NormalizedPolicySelector> NormalizeSelector(
        ProjectPolicy.SourceSelector selector
    );
}
