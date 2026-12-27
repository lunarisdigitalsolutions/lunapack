using Lunapack.Cli.Application.CommandExecution;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed class SourceProgressReporter(
    TextWriter? output,
    TimeProvider clock,
    bool showUpdates = true
) : IDisposable
{
    private static readonly TimeSpan _initialDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _refreshInterval = TimeSpan.FromSeconds(1);
    private readonly Lock _gate = new();
    private readonly AsyncLocal<Operation?> _current = new();
    private readonly LinkedList<Operation> _active = new();
    private readonly List<string> _deferredGuidance = [];
    private ITimer? _timer;
    private long? _lastRefresh;
    private int _suspensions;
    private bool _disposed;

    public static SourceProgressReporter Disabled { get; } = new(null, TimeProvider.System);

    public SourcePhase? CurrentPhase
    {
        get
        {
            lock (_gate)
            {
                return _current.Value?.Phase;
            }
        }
    }

    public Task<ManifestOperationResult<T>> TrackAsync<T>(
        string? configuredAlias,
        SourcePhase phase,
        Func<Task<ManifestOperationResult<T>>> work,
        CancellationToken cancellationToken = default
    ) =>
        output is null
            ? work()
            : TrackOperationAsync(configuredAlias, phase, work, cancellationToken);

    public void SetPhase(SourcePhase phase)
    {
        if (_current.Value is { } operation)
        {
            lock (_gate)
            {
                operation.Phase = phase;
            }
        }
    }

    public void SetPhase(SourcePhase phase, int? total, int completed = 0)
    {
        if (_current.Value is { } operation)
        {
            lock (_gate)
            {
                operation.Phase = phase;
                operation.Total = total;
                operation.Completed = completed;
            }
        }
    }

    public void SetCompleted(int completed)
    {
        if (_current.Value is { } operation)
        {
            lock (_gate)
            {
                operation.Completed = completed;
            }
        }
    }

    public IDisposable? Suspend()
    {
        if (output is null)
        {
            return null;
        }

        lock (_gate)
        {
            _suspensions++;
            return new Suspension(this);
        }
    }

    public void Dispose()
    {
        if (output is null)
        {
            return;
        }

        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _deferredGuidance.Clear();
        }
    }

    private async Task<ManifestOperationResult<T>> TrackOperationAsync<T>(
        string? configuredAlias,
        SourcePhase phase,
        Func<Task<ManifestOperationResult<T>>> work,
        CancellationToken cancellationToken
    )
    {
        var parent = _current.Value;
        var operation = new Operation(SafeAlias(configuredAlias), phase, clock.GetTimestamp());
        LinkedListNode<Operation> node;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            node = _active.AddLast(operation);
            if (parent is not null)
            {
                parent.Children++;
            }
            if (showUpdates && _active.Count == 1)
            {
                _timer ??= clock.CreateTimer(
                    _ => Refresh(),
                    null,
                    Timeout.InfiniteTimeSpan,
                    Timeout.InfiniteTimeSpan
                );
                _timer.Change(_initialDelay, _refreshInterval);
            }
        }

        _current.Value = operation;
        string? outcome = null;
        try
        {
            var result = await work();
            if (!result.IsSuccess)
            {
                outcome = cancellationToken.IsCancellationRequested
                    ? "was cancelled"
                    : "did not complete";
            }
            return result;
        }
        catch (OperationCanceledException)
        {
            outcome = "was cancelled";
            throw;
        }
        catch (TimeoutException)
        {
            outcome = "timed out";
            throw;
        }
        catch
        {
            outcome = "did not complete";
            throw;
        }
        finally
        {
            _current.Value = parent;
            Complete(node, parent, outcome);
        }
    }

    private void Complete(LinkedListNode<Operation> node, Operation? parent, string? outcome)
    {
        lock (_gate)
        {
            _active.Remove(node);
            if (parent is not null)
            {
                parent.Children--;
            }
            if (_active.Count == 0 && !_disposed)
            {
                _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
            if (_disposed || outcome is null)
            {
                return;
            }

            var (label, advice) = Describe(node.Value.Phase);
            var message = $"Source {node.Value.Alias}: {label} {outcome}. {advice}";
            if (_suspensions == 0)
            {
                Write(message);
            }
            else
            {
                _deferredGuidance.Add(message);
            }
        }
    }

    private void Refresh()
    {
        lock (_gate)
        {
            var now = clock.GetTimestamp();
            if (
                _disposed
                || _suspensions > 0
                || (_lastRefresh is { } last && clock.GetElapsedTime(last, now) < _refreshInterval)
            )
            {
                return;
            }

            for (var node = _active.First; node is not null; node = node.Next)
            {
                var operation = node.Value;
                var elapsed = clock.GetElapsedTime(operation.Start, now);
                if (operation.Children > 0 || elapsed < _initialDelay)
                {
                    continue;
                }

                var (label, _) = Describe(operation.Phase);
                var count = operation.Total is { } total
                    ? FormattableString.Invariant($"; {operation.Completed}/{total}")
                    : string.Empty;
                Write(
                    FormattableString.Invariant(
                        $"Source {operation.Alias}: {label} ({(long)elapsed.TotalSeconds}s{count})"
                    )
                );
                _lastRefresh = now;
                _active.Remove(node);
                _active.AddLast(node);
                return;
            }
        }
    }

    private void Resume()
    {
        lock (_gate)
        {
            if (--_suspensions == 0 && !_disposed)
            {
                foreach (var message in _deferredGuidance)
                {
                    Write(message);
                }
                _deferredGuidance.Clear();
            }
        }
    }

    private void Write(string message)
    {
        try
        {
            output?.WriteLine(message);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // Progress is optional; a closed diagnostic stream must not change the command result.
        }
    }

    private static string SafeAlias(string? alias) =>
        alias is { Length: > 0 and <= 64 }
        && char.IsAsciiLetterOrDigit(alias[0])
        && alias.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            ? alias
            : "(unnamed)";

    private static (string Label, string Advice) Describe(SourcePhase phase) =>
        phase switch
        {
            SourcePhase.ResolveGitRef => (
                "Resolve Git ref",
                "Check repository access and the configured ref before retrying."
            ),
            SourcePhase.FetchGitContent => (
                "Fetch Git content",
                "Check repository access and network connectivity before retrying."
            ),
            SourcePhase.ListGitFiles => (
                "List Git files",
                "Check the configured Git ref and repository contents."
            ),
            SourcePhase.CheckoutGitContent => (
                "Check out Git content",
                "Check repository access and available local disk space."
            ),
            SourcePhase.ValidateGitContent => (
                "Validate Git content",
                "Check that the configured ref contains the expected files."
            ),
            SourcePhase.ListOciRepositories => (
                "List OCI repositories",
                "Check registry access and repository listing permissions."
            ),
            SourcePhase.ListOciTags => (
                "List OCI tags",
                "Check registry access and tag listing permissions."
            ),
            SourcePhase.ReadOciManifest => (
                "Read OCI manifest",
                "Check registry access and whether the requested release exists."
            ),
            SourcePhase.DownloadOciContent => (
                "Download OCI content",
                "Check registry access, network connectivity, and local disk space."
            ),
            SourcePhase.ValidateOciContent => (
                "Validate OCI content",
                "Check that the registry contains a valid pack release."
            ),
            SourcePhase.PrepareOciPublication => (
                "Prepare OCI publication",
                "Check the pack contents and available local disk space."
            ),
            SourcePhase.CheckOciPublication => (
                "Check OCI publication target",
                "Check registry access and whether the release already exists."
            ),
            SourcePhase.UploadOciPublication => (
                "Upload OCI publication",
                "Check registry write permissions and verify whether the release exists before retrying."
            ),
            SourcePhase.VerifyOciPublication => (
                "Verify OCI publication",
                "Check what the registry published before retrying."
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(phase)),
        };

    private sealed class Operation(string alias, SourcePhase phase, long start)
    {
        public string Alias { get; } = alias;
        public SourcePhase Phase { get; set; } = phase;
        public long Start { get; } = start;
        public int Children { get; set; }
        public int? Total { get; set; }
        public int Completed { get; set; }
    }

    private sealed class Suspension(SourceProgressReporter owner) : IDisposable
    {
        public void Dispose() => owner.Resume();
    }
}
