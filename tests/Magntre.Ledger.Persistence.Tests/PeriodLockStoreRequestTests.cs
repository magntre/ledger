using Microsoft.Extensions.Logging.Abstractions;

namespace Magntre.Ledger.Persistence.Tests;

public class PeriodLockStoreRequestTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Lock_AfterYesterday_IsRefusedBeforeAnyDatabaseWork()
    {
        var store = Store(Now);

        Assert.Equal(new LockDateTooLate(new DateOnly(2026, 12, 21)), await store.LockAsync(new LedgerId(Guid.NewGuid()), new DateOnly(2026, 12, 22), Cancel));
        Assert.Equal(new LockDateTooLate(new DateOnly(2026, 12, 21)), await store.LockAsync(new LedgerId(Guid.NewGuid()), new DateOnly(2099, 12, 31), Cancel));
    }

    [Fact]
    public async Task Lock_UnsetDate_ThrowsBeforeAnyDatabaseWork() =>
        await Assert.ThrowsAsync<ArgumentException>(() => Store(Now).LockAsync(new LedgerId(Guid.NewGuid()), default, Cancel));

    [Fact]
    public async Task Lock_WithoutALedger_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store(Now).LockAsync(null!, new DateOnly(2026, 12, 1), Cancel));

    [Theory]
    [InlineData("2026-12-22T10:00:00+00:00", "2026-12-21")]
    [InlineData("2026-12-22T00:00:00+00:00", "2026-12-21")]
    [InlineData("2026-12-21T23:59:59+00:00", "2026-12-20")]
    [InlineData("2026-12-22T00:30:00+13:00", "2026-12-20")]
    [InlineData("2026-12-21T20:00:00-05:00", "2026-12-21")]
    [InlineData("2027-01-01T08:00:00+00:00", "2026-12-31")]
    [InlineData("2028-03-01T08:00:00+00:00", "2028-02-29")]
    public void Latest_IsTheDayBeforeTheUtcDate(string now, string expected) =>
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), LockDates.Latest(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static PeriodLockStore Store(DateTimeOffset now) =>
        new(
            new LedgerDbContext(LedgerDbContext.CreateOptions("Host=unused"), new TenantId(Guid.NewGuid())),
            Callers.Plugin,
            new FixedTimeProvider(now),
            new AppendSettings(),
            NullLogger<PeriodLockStore>.Instance);
}
