using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Doctor;

internal sealed class GitDoctorRemoteSourceProvider(IGitProcessRunner gitProcessRunner)
    : IDoctorRemoteSourceProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Git;

    public Task<DoctorRemoteProbeResult> ProbeAsync(
        string projectDirectory,
        ProjectState projectState,
        ProjectConfiguration.Source source,
        CancellationToken cancellationToken
    ) =>
        ProbeAsync(
            source as ProjectConfiguration.GitSource
                ?? throw new ArgumentException("A Git source is required.", nameof(source)),
            cancellationToken
        );

    public async Task<DoctorRemoteProbeResult> ProbeAsync(
        ProjectConfiguration.GitSource source,
        CancellationToken cancellationToken
    )
    {
        var transport = ClassifyTransport(source.Url);
        if (transport == GitTransport.Insecure)
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Inconclusive,
                "The configured Git transport is plaintext and was not contacted.",
                "Use an HTTPS or SSH repository URL."
            );
        }

        if (transport == GitTransport.Invalid)
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The configured Git URL could not be probed safely.",
                "Correct the configured repository URL."
            );
        }

        var command = await gitProcessRunner.RunAsync(
            [
                "-c",
                "credential.helper=",
                "-c",
                "credential.interactive=never",
                "-c",
                "core.askPass=",
                "-c",
                "http.extraHeader=",
                "ls-remote",
                "--symref",
                "--exit-code",
                "--",
                source.Url,
                "HEAD",
            ],
            TimeSpan.FromSeconds(DoctorService.NetworkSourceTimeoutSeconds),
            GitTransportMode.SecureOnly,
            source.Url,
            cancellationToken
        );
        if (command.IsSuccess)
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Success,
                "The configured Git repository is reachable."
            );
        }

        var error = command.Error ?? "Git source probe failed.";
        if (error.Contains("timed out", StringComparison.OrdinalIgnoreCase))
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Failure,
                "The Git probe timed out.",
                "Verify network, DNS, and repository host availability."
            );
        }

        if (
            transport == GitTransport.Https
            && error.Contains("authentication", StringComparison.OrdinalIgnoreCase)
        )
        {
            return new DoctorRemoteProbeResult(
                DoctorRemoteProbeOutcome.Inconclusive,
                "The Git repository requires authentication; doctor did not invoke credential helpers or prompts.",
                "Authenticate with Git, then rerun the project operation."
            );
        }

        return new DoctorRemoteProbeResult(
            DoctorRemoteProbeOutcome.Failure,
            "The Git repository could not be reached.",
            "Verify the repository URL, DNS/TLS configuration, and access permissions."
        );
    }

    private static GitTransport ClassifyTransport(string url)
    {
        if (url.StartsWith('-'))
        {
            return GitTransport.Invalid;
        }

        if (Path.IsPathRooted(url))
        {
            return GitTransport.Local;
        }

        if (
            !url.Contains("://", StringComparison.Ordinal)
            && url.IndexOf(':', StringComparison.Ordinal) > 0
        )
        {
            return GitTransport.Secure;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return uri.Scheme.ToLowerInvariant() switch
            {
                "https" => GitTransport.Https,
                "ssh" => GitTransport.Secure,
                "file" => GitTransport.Local,
                "http" or "git" => GitTransport.Insecure,
                _ => GitTransport.Invalid,
            };
        }

        return GitTransport.Invalid;
    }

    private enum GitTransport
    {
        Https,
        Secure,
        Local,
        Insecure,
        Invalid,
    }
}
