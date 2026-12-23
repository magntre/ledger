namespace Magntre.Sdk.Tokens.Tests;

internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    private long timestamp;

    public DateTimeOffset Now { get; set; } = now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public static TestClock AtSecond(long second) => new(DateTimeOffset.FromUnixTimeSeconds(second));

    public override DateTimeOffset GetUtcNow() => Now;

    public override long GetTimestamp() => timestamp;

    public void Elapse(TimeSpan time) => timestamp += time.Ticks;
}
