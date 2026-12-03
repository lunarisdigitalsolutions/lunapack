using System.IO.Abstractions;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Doctor;

internal sealed class OciDoctorRemoteSourceProvider(
    IFileSystem fileSystem,
    IOciRegistryAvailabilityClient ociRegistryClient,
    ISourceCredentialStore credentialStore,
    bool? canReadStoredCredentials = null
) : IDoctorRemoteSourceProvider
{
    private readonly bool _canReadStoredCredentials =
        canReadStoredCredentials ?? OperatingSystem.IsWindows();

    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public Task<DoctorRemoteProbeResult> ProbeAsync(
        string projectDirectory,
        ProjectState projectState,
        ProjectConfiguration.Source source,
        CancellationToken cancellationToken
    )
    {
        var oci =
            source as ProjectConfiguration.OciSource
            ?? throw new ArgumentException("An OCI source is required.", nameof(source));
        return ProbeAsync(
            projectDirectory,
            oci,
            FindOciProbePackId(projectState, oci),
            cancellationToken
        );
    }

    public async Task<DoctorRemoteProbeResult> ProbeAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        string? packId,
        CancellationToken cancellationToken
    )
    {
        if (!Uri.TryCreate(source.Url, UriKind.Absolute, out var registry))
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The OCI registry URL is invalid.",
                "Correct the configured registry URL."
            );
        }

        var identity = OciSourceCredentialIdentity.Create(fileSystem, projectDirectory, source);
        var credentialPartition = identity.Value ?? $"lunapack-doctor-invalid:{source.Name}";
        var credential = GetStoredCredential(credentialPartition);
        string? repository = null;
        if (packId is not null)
        {
            var repositoryResult = OciRepositoryTagMapper.CreateRepository(source, packId);
            if (repositoryResult.Value is not { } mappedRepository)
            {
                return new DoctorRemoteProbeResult(
                    DoctorRemoteProbeOutcome.Failure,
                    "The configured OCI repository path could not be validated.",
                    "Correct the source path or requested pack ID."
                );
            }

            repository = mappedRepository;
        }

        var result = await ociRegistryClient.ProbeAsync(
            registry,
            repository,
            credential,
            credentialPartition,
            cancellationToken
        );
        if (result.IsSuccess)
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Success,
                "The OCI registry endpoint is reachable."
            );
        }

        var failure = result.Failure;
        if (failure is null)
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The OCI registry probe returned no result.",
                "Verify the configured registry endpoint."
            );
        }

        if (
            failure.Kind
                is OciRegistryFailureKind.AuthenticationRequired
                    or OciRegistryFailureKind.AuthorizationDenied
            && credential is null
        )
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Inconclusive,
                "The OCI registry requires credentials that doctor did not open or prompt for.",
                "Use the normal project operation to validate existing registry access."
            );
        }

        return CreateFailure(failure);
    }

    private static DoctorRemoteProbeResult CreateFailure(OciRegistryFailure failure) =>
        failure.Kind switch
        {
            OciRegistryFailureKind.AuthenticationRequired => new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "Existing OCI credentials were rejected by the registry.",
                "Refresh the source-bound credential through a normal interactive operation."
            ),
            OciRegistryFailureKind.AuthorizationDenied => new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The registry denied access to the configured identity.",
                "Grant the identity permission to the configured registry path."
            ),
            OciRegistryFailureKind.Timeout => new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The OCI registry probe timed out.",
                "Verify network, DNS, and registry host availability."
            ),
            OciRegistryFailureKind.Dns => new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The OCI registry hostname could not be resolved.",
                "Verify DNS configuration and the registry hostname."
            ),
            OciRegistryFailureKind.Tls => new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "TLS verification failed for the OCI registry.",
                "Correct certificate trust; do not disable TLS verification."
            ),
            OciRegistryFailureKind.InvalidResponse => new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The OCI registry returned an invalid or unsafe response.",
                "Verify the endpoint and registry authentication configuration."
            ),
            _ => new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The OCI registry endpoint was unavailable.",
                "Verify the configured endpoint, network access, and registry availability."
            ),
        };

    private static string? FindOciProbePackId(
        ProjectState projectState,
        ProjectConfiguration.OciSource source
    ) =>
        projectState
            .LockFile.Packs.Where(pack =>
                string.Equals(pack.SourceName, source.Name, StringComparison.Ordinal)
                && pack.OciSource is not null
            )
            .Select(pack => pack.Id)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();

    private OciRegistryCredential? GetStoredCredential(string credentialPartition)
    {
        if (!_canReadStoredCredentials)
        {
            return null;
        }

        var stored = credentialStore.Get(credentialPartition);
        if (!stored.IsSuccess || stored.Value is not { } credential)
        {
            return null;
        }

        return
            string.IsNullOrWhiteSpace(credential.Username)
            || string.IsNullOrWhiteSpace(credential.Password)
            || credential.Username.Any(char.IsControl)
            || credential.Password.Any(char.IsControl)
            ? null
            : credential;
    }
}
