namespace Magntre.Sdk.Tokens;

internal static class ShortSleep
{
    public static Task SleepUpToASecond(this TimeProvider time, TimeSpan left, CancellationToken stop) =>
        Task.Delay(TimeSpan.FromMilliseconds(Math.Min(Math.Ceiling(left.TotalMilliseconds), 1000)), time, stop);
}
