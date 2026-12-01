using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Doctor;

internal interface IDoctorRemoteSourceProvider : IProjectSourceCapability
{
    Task<DoctorRemoteProbeResult> ProbeAsync(
        string projectDirectory,
        ProjectState projectState,
        ProjectConfiguration.Source source,
        CancellationToken cancellationToken
    );
}
