using Lunapack.Cli.Project;

namespace Lunapack.Cli.Doctor;

internal interface IDoctorRemoteSourceProbe
{
    bool CanProbe(ProjectConfiguration.Source source);

    Task<DoctorRemoteProbeResult> ProbeAsync(
        string projectDirectory,
        ProjectState projectState,
        ProjectConfiguration.Source source,
        CancellationToken cancellationToken
    );
}
