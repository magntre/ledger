namespace Magntre.Ledger.Persistence;

internal static class LockDates
{
    public static DateOnly Latest(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime).AddDays(-1);
}
