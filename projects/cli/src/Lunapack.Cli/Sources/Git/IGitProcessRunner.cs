using Lunapack.Cli.Application.CommandExecution;

namespace Lunapack.Cli.Sources.Git;

internal interface IGitProcessRunner
{
    Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken
    );

    Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    ) => RunAsync(arguments, timeout, cancellationToken);

    Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        GitTransportMode transportMode,
        string? repositoryUrl,
        CancellationToken cancellationToken
    ) => RunAsync(arguments, timeout, transportMode, cancellationToken);

    /// <summary>
    /// Runs Git with <paramref name="standardInput"/> and returns the raw standard output bytes,
    /// failing when they exceed <paramref name="standardOutputByteLimit"/>.
    /// </summary>
    Task<ManifestOperationResult<byte[]>> RunBinaryAsync(
        IReadOnlyList<string> arguments,
        string standardInput,
        TimeSpan timeout,
        long standardOutputByteLimit,
        string outputName,
        GitTransportMode transportMode,
        string? repositoryUrl,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            ManifestOperationResult<byte[]>.Failure(
                "Git standard input is not supported by this process runner."
            )
        );

    /// <summary>
    /// Runs Git and returns its standard output, failing when it exceeds
    /// <paramref name="standardOutputByteLimit"/>.
    /// </summary>
    /// <remarks>
    /// The default applies the limit to what <see cref="RunAsync(IReadOnlyList{string}, TimeSpan, GitTransportMode, string?, CancellationToken)"/>
    /// captured, which suits runners that return complete output. A runner whose capture is
    /// smaller than the limit must implement this member and size its capture to the limit.
    /// </remarks>
    async Task<ManifestOperationResult<GitProcessOutput>> RunBoundedAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        long standardOutputByteLimit,
        string outputName,
        GitTransportMode transportMode,
        string? repositoryUrl,
        CancellationToken cancellationToken
    ) =>
        GitBoundedOutput.ApplyByteLimit(
            await RunAsync(arguments, timeout, transportMode, repositoryUrl, cancellationToken),
            standardOutputByteLimit,
            outputName
        );

    /// <summary>
    /// Runs Git and returns its standard output as records split by
    /// <paramref name="recordSeparator"/>, failing when the output exceeds
    /// <paramref name="recordLimit"/>, <paramref name="outputByteLimit"/> or
    /// <paramref name="recordByteLimit"/>.
    /// </summary>
    /// <remarks>
    /// The default applies the limits to what <see cref="RunAsync(IReadOnlyList{string}, TimeSpan, GitTransportMode, string?, CancellationToken)"/>
    /// captured, which suits runners that return complete output. A runner whose capture is
    /// smaller than the limit must implement this member and size its capture to the limit.
    /// </remarks>
    async Task<ManifestOperationResult<GitProcessOutput>> RunBoundedRecordsAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        long recordLimit,
        string outputName,
        byte recordSeparator,
        long outputByteLimit,
        long? recordByteLimit,
        GitTransportMode transportMode,
        string? repositoryUrl,
        CancellationToken cancellationToken
    ) =>
        GitBoundedOutput.ApplyRecordLimits(
            await RunAsync(arguments, timeout, transportMode, repositoryUrl, cancellationToken),
            recordLimit,
            outputName,
            recordSeparator,
            outputByteLimit,
            recordByteLimit
        );
}
