namespace Lunapack.Cli.UnitTests.TestSupport;

internal sealed class ProgressClock : TimeProvider, IDisposable
{
    private ProgressTimer? _timer;
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        _timer = new ProgressTimer(this, callback, state);
        _timer.Change(dueTime, period);
        return _timer;
    }

    public void Advance(TimeSpan interval)
    {
        var target = _ticks + interval.Ticks;
        while (_timer is { Due: { } due } timer && due <= target)
        {
            _ticks = due;
            timer.Fire();
        }

        _ticks = target;
    }

    public void Dispose() => _timer?.Dispose();

    private sealed class ProgressTimer(ProgressClock clock, TimerCallback callback, object? state)
        : ITimer
    {
        private TimeSpan _period;

        public long? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._ticks + dueTime.Ticks;
            _period = period;
            return true;
        }

        public void Fire()
        {
            Change(_period, _period);
            callback(state);
        }

        public void Dispose() => Due = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
