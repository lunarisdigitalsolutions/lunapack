using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources.Git;

internal sealed partial class GitRefResolver(
    IGitProcessRunner processRunner,
    bool memoizeResolutions = false,
    SourceProgressReporter? sourceProgress = null
)
{
    private const int DefaultTimeoutSeconds = 300;
    private const long MaximumRemoteAvailabilityOutputBytes = 64L * 1024;

    private readonly ConcurrentDictionary<ResolutionKey, MemoizedResolution> _resolutions = new();

    /// <summary>
    /// Resolves the source ref. When memoization is enabled, successful symbolic resolutions are
    /// reused for the lifetime of this resolver. Exact commits are only shared while in flight so
    /// each later use rechecks remote access.
    /// </summary>
    public async Task<ManifestOperationResult<GitSourceResolution>> ResolveAsync(
        ProjectConfiguration.GitSource source,
        string? cachedDefaultBranch,
        CancellationToken cancellationToken,
        GitTransportMode transportMode = GitTransportMode.SecureOnly
    )
    {
        if (!memoizeResolutions)
        {
            return await ResolveUncachedAsync(
                source,
                cachedDefaultBranch,
                transportMode,
                cancellationToken
            );
        }

        cancellationToken.ThrowIfCancellationRequested();
        var sourceSnapshot = source with { };
        var key = new ResolutionKey(
            sourceSnapshot.Name,
            sourceSnapshot.Url,
            sourceSnapshot.Ref,
            sourceSnapshot.Path,
            sourceSnapshot.TimeoutSeconds,
            sourceSnapshot.Type,
            cachedDefaultBranch,
            transportMode
        );

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pending = _resolutions.GetOrAdd(key, _ => new MemoizedResolution(
                operationCancellation =>
                    ResolveUncachedAsync(
                        sourceSnapshot,
                        cachedDefaultBranch,
                        transportMode,
                        operationCancellation
                    ),
                retainSuccessfulResult: !IsCommit(sourceSnapshot.Ref)
                    && !IsCommit(cachedDefaultBranch),
                evict: resolution => RemoveResolution(key, resolution)
            ));
            if (!pending.TryAcquire(cancellationToken, out var sharedResolution))
            {
                continue;
            }

            var callerCanceled = false;
            try
            {
                return await sharedResolution.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                callerCanceled = true;
                throw;
            }
            finally
            {
                pending.Release(callerCanceled);
            }
        }
    }

    private void RemoveResolution(ResolutionKey key, MemoizedResolution pending) =>
        _resolutions.TryRemove(new KeyValuePair<ResolutionKey, MemoizedResolution>(key, pending));

    private async Task<ManifestOperationResult<GitSourceResolution>> ResolveUncachedAsync(
        ProjectConfiguration.GitSource source,
        string? cachedDefaultBranch,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        var repository = SourceIdentityNormalizer.NormalizeRepository(source.Url);
        if (!repository.IsSuccess)
        {
            return ManifestOperationResult<GitSourceResolution>.Failure(
                "The Git repository location is invalid."
            );
        }

        var timeout = TimeSpan.FromSeconds(source.TimeoutSeconds ?? DefaultTimeoutSeconds);
        if (source.Ref is { } configuredRef)
        {
            return await ResolveExplicitRefAsync(
                source.Url,
                source.Name,
                configuredRef,
                timeout,
                transportMode,
                cancellationToken
            );
        }

        if (cachedDefaultBranch is { } defaultBranch)
        {
            var cachedResolution = await ResolveExplicitRefAsync(
                source.Url,
                source.Name,
                defaultBranch,
                timeout,
                transportMode,
                cancellationToken
            );
            if (cachedResolution.IsSuccess)
            {
                return cachedResolution.Value is { } resolution
                    ? ManifestOperationResult<GitSourceResolution>.Success(
                        resolution with
                        {
                            DefaultBranch = defaultBranch,
                        }
                    )
                    : ManifestOperationResult<GitSourceResolution>.Failure(
                        "Git returned no resolution for the cached default branch."
                    );
            }
        }

        return await ResolveRemoteHeadAsync(
            source.Url,
            source.Name,
            timeout,
            transportMode,
            cancellationToken
        );
    }

    public Task<ManifestOperationResult<GitCanonicalRef>> ResolveCanonicalRefAsync(
        string repositoryUrl,
        string reference,
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        GitTransportMode transportMode = GitTransportMode.SecureOnly,
        string? sourceName = null
    ) =>
        (sourceProgress ?? SourceProgressReporter.Disabled).TrackAsync(
            sourceName,
            SourcePhase.ResolveGitRef,
            () =>
                ResolveCanonicalRefCoreAsync(
                    repositoryUrl,
                    reference,
                    timeout,
                    transportMode,
                    sourceName,
                    cancellationToken
                ),
            cancellationToken
        );

    private async Task<ManifestOperationResult<GitCanonicalRef>> ResolveCanonicalRefCoreAsync(
        string repositoryUrl,
        string reference,
        TimeSpan? timeout,
        GitTransportMode transportMode,
        string? sourceName,
        CancellationToken cancellationToken
    )
    {
        var repository = SourceIdentityNormalizer.NormalizeRepository(repositoryUrl);
        if (!repository.IsSuccess)
        {
            return ManifestOperationResult<GitCanonicalRef>.Failure(
                "The Git repository location is invalid."
            );
        }

        var trimmedReference = reference?.Trim() ?? string.Empty;
        if (trimmedReference.Length == 0)
        {
            return ManifestOperationResult<GitCanonicalRef>.Failure(
                "A Git ref is required to canonicalize an external source."
            );
        }

        if (CommitPattern().IsMatch(trimmedReference))
        {
            return await ResolveCanonicalCommitAsync(
                repositoryUrl,
                trimmedReference,
                sourceName,
                timeout,
                transportMode,
                cancellationToken
            );
        }

        var command = await processRunner.RunAsync(
            ["ls-remote", "--exit-code", "--", repositoryUrl, trimmedReference],
            timeout ?? TimeSpan.FromSeconds(DefaultTimeoutSeconds),
            transportMode,
            repositoryUrl,
            cancellationToken
        );
        if (command.Value is not { } output)
        {
            return ManifestOperationResult<GitCanonicalRef>.Failure(
                GitSourceFailureFormatter.Format(
                    sourceName,
                    command.Error,
                    $"Unable to resolve Git ref '{reference}'."
                )
            );
        }

        if (output.StandardOutputTruncated)
        {
            return ManifestOperationResult<GitCanonicalRef>.Failure(
                "Git ref output was truncated; the ref cannot be resolved safely."
            );
        }

        var candidates = ParseCanonicalRefs(output.StandardOutput);
        if (candidates.Count == 0)
        {
            return ManifestOperationResult<GitCanonicalRef>.Failure(
                $"Git ref '{reference}' did not resolve to an immutable commit."
            );
        }

        if (candidates.Count > 1)
        {
            return ManifestOperationResult<GitCanonicalRef>.Failure(
                $"Git ref '{reference}' is ambiguous and matches {string.Join(", ", candidates.Keys.Order(StringComparer.Ordinal))}."
            );
        }

        var (canonicalRef, resolvedCommit) = candidates.First();
        return ManifestOperationResult<GitCanonicalRef>.Success(
            new GitCanonicalRef(canonicalRef, resolvedCommit)
        );
    }

    private async Task<ManifestOperationResult<GitCanonicalRef>> ResolveCanonicalCommitAsync(
        string repositoryUrl,
        string reference,
        string? sourceName,
        TimeSpan? timeout,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        var availability = await VerifyRemoteAvailabilityAsync(
            repositoryUrl,
            sourceName,
            timeout ?? TimeSpan.FromSeconds(DefaultTimeoutSeconds),
            transportMode,
            cancellationToken
        );
        if (!availability.IsSuccess)
        {
            return ManifestOperationResult<GitCanonicalRef>.Failure(
                availability.Error ?? "Unable to verify the remote Git repository.",
                availability.ErrorKind
            );
        }

        var commit = reference.ToLowerInvariant();
        return ManifestOperationResult<GitCanonicalRef>.Success(
            new GitCanonicalRef(commit, commit)
        );
    }

    internal static Dictionary<string, string> ParseCanonicalRefs(string output)
    {
        var candidates = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 2 || !CommitPattern().IsMatch(fields[0]))
            {
                continue;
            }

            var isPeeled = fields[1].EndsWith("^{}", StringComparison.Ordinal);
            var refName = isPeeled ? fields[1][..^3] : fields[1];
            if (isPeeled || !candidates.ContainsKey(refName))
            {
                candidates[refName] = fields[0].ToLowerInvariant();
            }
        }

        return candidates;
    }

    private async Task<ManifestOperationResult<GitSourceResolution>> ResolveExplicitRefAsync(
        string repositoryUrl,
        string sourceName,
        string reference,
        TimeSpan timeout,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        if (CommitPattern().IsMatch(reference))
        {
            var availability = await VerifyRemoteAvailabilityAsync(
                repositoryUrl,
                sourceName,
                timeout,
                transportMode,
                cancellationToken
            );
            if (!availability.IsSuccess)
            {
                return ManifestOperationResult<GitSourceResolution>.Failure(
                    availability.Error ?? "Unable to verify the remote Git repository.",
                    availability.ErrorKind
                );
            }

            return ManifestOperationResult<GitSourceResolution>.Success(
                new GitSourceResolution(reference.ToLowerInvariant(), null)
            );
        }

        var command = await processRunner.RunAsync(
            ["ls-remote", "--exit-code", "--", repositoryUrl, reference],
            timeout,
            transportMode,
            repositoryUrl,
            cancellationToken
        );
        if (command.Value is not { } output)
        {
            return ManifestOperationResult<GitSourceResolution>.Failure(
                GitSourceFailureFormatter.Format(
                    sourceName,
                    command.Error,
                    $"Unable to resolve Git ref '{reference}'."
                )
            );
        }

        if (output.StandardOutputTruncated)
        {
            return ManifestOperationResult<GitSourceResolution>.Failure(
                "Git ref output was truncated; the ref cannot be resolved safely."
            );
        }

        var resolvedCommit = ParseResolvedCommit(output.StandardOutput);
        return resolvedCommit is null
            ? ManifestOperationResult<GitSourceResolution>.Failure(
                $"Git ref '{reference}' did not resolve to an immutable commit."
            )
            : ManifestOperationResult<GitSourceResolution>.Success(
                new GitSourceResolution(resolvedCommit, null)
            );
    }

    private async Task<ManifestOperationResult<bool>> VerifyRemoteAvailabilityAsync(
        string repositoryUrl,
        string? sourceName,
        TimeSpan timeout,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var command = await processRunner.RunBoundedAsync(
            ["ls-remote", "--exit-code", "--", repositoryUrl, "HEAD"],
            timeout,
            MaximumRemoteAvailabilityOutputBytes,
            "Git remote availability output",
            transportMode,
            repositoryUrl,
            cancellationToken
        );
        if (command.Value is not { } output)
        {
            return ManifestOperationResult<bool>.Failure(
                GitSourceFailureFormatter.Format(
                    sourceName,
                    command.Error,
                    "Unable to verify access to the remote Git repository."
                ),
                command.ErrorKind
            );
        }

        return output.StandardOutputTruncated
            ? ManifestOperationResult<bool>.Failure(
                "Git remote availability output was truncated; repository access cannot be verified safely."
            )
            : ManifestOperationResult<bool>.Success(true);
    }

    private async Task<ManifestOperationResult<GitSourceResolution>> ResolveRemoteHeadAsync(
        string repositoryUrl,
        string sourceName,
        TimeSpan timeout,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        var command = await processRunner.RunAsync(
            ["ls-remote", "--symref", "--", repositoryUrl, "HEAD"],
            timeout,
            transportMode,
            repositoryUrl,
            cancellationToken
        );
        if (command.Value is not { } output)
        {
            return ManifestOperationResult<GitSourceResolution>.Failure(
                GitSourceFailureFormatter.Format(
                    sourceName,
                    command.Error,
                    "Unable to resolve the remote Git HEAD."
                )
            );
        }

        if (output.StandardOutputTruncated)
        {
            return ManifestOperationResult<GitSourceResolution>.Failure(
                "Git ref output was truncated; the remote HEAD cannot be resolved safely."
            );
        }

        var defaultBranch = ParseDefaultBranch(output.StandardOutput);
        var resolvedCommit = ParseResolvedCommit(output.StandardOutput);
        return defaultBranch is null || resolvedCommit is null
            ? ManifestOperationResult<GitSourceResolution>.Failure(
                "Remote Git HEAD did not identify a default branch and immutable commit."
            )
            : ManifestOperationResult<GitSourceResolution>.Success(
                new GitSourceResolution(resolvedCommit, defaultBranch)
            );
    }

    internal static string? ParseDefaultBranch(string output)
    {
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmedLine = line.Trim();
            if (!trimmedLine.StartsWith("ref: refs/heads/", StringComparison.Ordinal))
            {
                continue;
            }

            var headSeparator = trimmedLine.IndexOf('\t');
            if (headSeparator < 0 || !trimmedLine.EndsWith("\tHEAD", StringComparison.Ordinal))
            {
                continue;
            }

            var branch = trimmedLine["ref: refs/heads/".Length..headSeparator];
            return branch.Length == 0 ? null : branch;
        }

        return null;
    }

    internal static string? ParseResolvedCommit(string output)
    {
        string? resolvedCommit = null;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 2 || !CommitPattern().IsMatch(fields[0]))
            {
                continue;
            }

            if (fields[1].EndsWith("^{}", StringComparison.Ordinal))
            {
                return fields[0].ToLowerInvariant();
            }

            resolvedCommit ??= fields[0].ToLowerInvariant();
        }

        return resolvedCommit;
    }

    internal static bool IsCommit(string? value) =>
        value is not null && CommitPattern().IsMatch(value);

    private sealed class MemoizedResolution(
        Func<CancellationToken, Task<ManifestOperationResult<GitSourceResolution>>> operation,
        bool retainSuccessfulResult,
        Action<MemoizedResolution> evict
    )
    {
        private readonly Lock _sync = new();
        private CancellationTokenSource? _operationCancellation;
        private Task<ManifestOperationResult<GitSourceResolution>>? _operationTask;
        private int _waiterCount;
        private bool _evicted;

        public bool TryAcquire(
            CancellationToken cancellationToken,
            out Task<ManifestOperationResult<GitSourceResolution>> operationTask
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (_evicted)
                {
                    operationTask = null!;
                    return false;
                }

                cancellationToken.ThrowIfCancellationRequested();
                _waiterCount++;
                if (_operationTask is null)
                {
                    var operationCancellation = new CancellationTokenSource();
                    _operationCancellation = operationCancellation;
                    _operationTask = ExecuteAsync(operationCancellation.Token);
                }

                operationTask = _operationTask;
                return true;
            }
        }

        public void Release(bool callerCanceled)
        {
            CancellationTokenSource? cancellation = null;
            var shouldEvict = false;
            lock (_sync)
            {
                _waiterCount--;
                if (callerCanceled && _waiterCount == 0 && !_evicted)
                {
                    _evicted = true;
                    cancellation = _operationCancellation;
                    _operationCancellation = null;
                    shouldEvict = true;
                }
            }

            if (shouldEvict)
            {
                CompleteEviction(cancellation, cancelOperation: true);
            }
        }

        private async Task<ManifestOperationResult<GitSourceResolution>> ExecuteAsync(
            CancellationToken cancellationToken
        )
        {
            try
            {
                var result = await operation(cancellationToken);
                if (retainSuccessfulResult && result.IsSuccess && result.Value is not null)
                {
                    RetainSuccessfulCompletion();
                }
                else
                {
                    Evict(cancelOperation: false);
                }

                return result;
            }
            catch
            {
                Evict(cancelOperation: false);
                throw;
            }
        }

        private void RetainSuccessfulCompletion()
        {
            CancellationTokenSource? cancellation = null;
            lock (_sync)
            {
                if (_evicted)
                {
                    return;
                }

                cancellation = _operationCancellation;
                _operationCancellation = null;
            }

            cancellation?.Dispose();
        }

        private void Evict(bool cancelOperation)
        {
            CancellationTokenSource? cancellation = null;
            lock (_sync)
            {
                if (_evicted)
                {
                    return;
                }

                _evicted = true;
                cancellation = _operationCancellation;
                _operationCancellation = null;
            }

            CompleteEviction(cancellation, cancelOperation);
        }

        private void CompleteEviction(CancellationTokenSource? cancellation, bool cancelOperation)
        {
            try
            {
                if (cancelOperation)
                {
                    cancellation?.Cancel();
                }
            }
            finally
            {
                evict(this);
                cancellation?.Dispose();
            }
        }
    }

    private sealed record ResolutionKey(
        string Name,
        string Url,
        string? Ref,
        string? Path,
        int? TimeoutSeconds,
        string Type,
        string? CachedDefaultBranch,
        GitTransportMode TransportMode
    );

    [GeneratedRegex("^[A-Fa-f0-9]{40}(?:[A-Fa-f0-9]{24})?$", RegexOptions.None, 1000)]
    private static partial Regex CommitPattern();
}
