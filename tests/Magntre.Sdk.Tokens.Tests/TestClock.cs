namespace Magntre.Sdk.Tokens.Tests;

internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    private static readonly TimeSpan LongestSleep = TimeSpan.FromSeconds(1);

    private readonly Lock gate = new();
    private readonly List<Timer> armed = [];
    private TaskCompletionSource<long> asleep = NewSleep();
    private long timestamp;

    public DateTimeOffset Now { get; set; } = now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public static TestClock AtSecond(long second) => new(DateTimeOffset.FromUnixTimeSeconds(second));

    public override DateTimeOffset GetUtcNow() => Now;

    public override long GetTimestamp() => timestamp;

    public void Elapse(TimeSpan time) => timestamp += time.Ticks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, () => callback(state));
        timer.Change(dueTime, period);
        return timer;
    }

    public TimeSpan UntilNextTimer()
    {
        lock (gate)
        {
            return TimeSpan.FromTicks(armed.Min(timer => timer.Due) - timestamp);
        }
    }

    public Task<long> Asleep()
    {
        lock (gate)
        {
            return asleep.Task;
        }
    }

    public void Advance(TimeSpan time)
    {
        var end = timestamp + time.Ticks;
        while (NextDueBy(end) is { } timer)
        {
            MoveTo(timer.Due);
            timer.Fire();
        }

        MoveTo(end);
    }

    public async Task RunFor(TimeSpan time)
    {
        var end = timestamp + time.Ticks;
        var test = TestContext.Current.CancellationToken;
        while (await Asleep().WaitAsync(TimeSpan.FromSeconds(10), test) is var due && due <= end)
        {
            Advance(TimeSpan.FromTicks(due - timestamp));
        }

        Advance(TimeSpan.FromTicks(end - timestamp));
    }

    private static TaskCompletionSource<long> NewSleep() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void MoveTo(long end)
    {
        Now += TimeSpan.FromTicks(end - timestamp);
        timestamp = end;
    }

    private Timer? NextDueBy(long end)
    {
        lock (gate)
        {
            var timer = armed.Where(candidate => candidate.Due <= end).MinBy(candidate => candidate.Due);
            if (timer is not null)
            {
                armed.Remove(timer);
                if (timer.IsSleep)
                {
                    asleep = NewSleep();
                }
            }

            return timer;
        }
    }

    private sealed class Timer(TestClock clock, Action fire) : ITimer
    {
        public long Due { get; private set; }

        public bool IsSleep { get; private set; }

        public Action Fire { get; } = fire;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock.gate)
            {
                clock.armed.Remove(this);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    Due = clock.timestamp + dueTime.Ticks;
                    IsSleep = dueTime <= LongestSleep;
                    clock.armed.Add(this);
                    if (IsSleep)
                    {
                        clock.asleep.TrySetResult(Due);
                    }
                }

                return true;
            }
        }

        public void Dispose()
        {
            lock (clock.gate)
            {
                clock.armed.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
