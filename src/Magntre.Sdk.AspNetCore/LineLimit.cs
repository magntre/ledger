namespace Magntre.Sdk.AspNetCore;

internal sealed class LineLimit(TimeProvider time)
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    private readonly Lock gate = new();
    private long? written;
    private long leftOutSince;

    public bool TryTake(out long leftOut)
    {
        lock (gate)
        {
            if (written is { } last && time.GetElapsedTime(last) < Every)
            {
                leftOutSince++;
                leftOut = 0;
                return false;
            }

            written = time.GetTimestamp();
            leftOut = leftOutSince;
            leftOutSince = 0;
            return true;
        }
    }
}
