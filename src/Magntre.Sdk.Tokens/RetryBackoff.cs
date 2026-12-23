namespace Magntre.Sdk.Tokens;

internal sealed class RetryBackoff(Random random)
{
    private static readonly (int From, int To)[] Seconds = [(1, 2), (2, 4), (4, 8), (8, 16), (16, 30)];

    private int step;

    public TimeSpan Next()
    {
        var (from, to) = Seconds[step];
        step = Math.Min(step + 1, Seconds.Length - 1);
        return TimeSpan.FromSeconds(from + ((to - from) * random.NextDouble()));
    }

    public void Reset() => step = 0;
}
