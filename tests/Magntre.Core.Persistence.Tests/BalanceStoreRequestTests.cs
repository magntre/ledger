using Microsoft.Extensions.Logging.Abstractions;

namespace Magntre.Core.Persistence.Tests;

public class BalanceStoreRequestTests
{
    private static readonly CurrencyCode Usd = CurrencyCode.Parse("USD");

    [Fact]
    public async Task Balance_UnsetDate_ThrowsBeforeAnyDatabaseWork() =>
        await Assert.ThrowsAsync<ArgumentException>(() => Store().BalanceAsync(new LedgerId(Guid.NewGuid()), new AccountId(Guid.NewGuid()), default, Cancel));

    [Fact]
    public async Task Balance_WithoutALedger_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store().BalanceAsync(null!, new AccountId(Guid.NewGuid()), new DateOnly(2026, 12, 1), Cancel));

    [Fact]
    public async Task Balance_WithoutAnAccount_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store().BalanceAsync(new LedgerId(Guid.NewGuid()), null!, new DateOnly(2026, 12, 1), Cancel));

    [Theory]
    [InlineData(10, 4, 6)]
    [InlineData(4, 10, -6)]
    [InlineData(7, 7, 0)]
    [InlineData(long.MaxValue, 0, long.MaxValue)]
    [InlineData(0, long.MaxValue, -long.MaxValue)]
    public void Net_IsDebitsLessCredits_AndNeverOverflows(long debits, long credits, long expected) =>
        Assert.Equal(expected, new CurrencyBalance(Usd, debits, credits).Net);

    [Theory]
    [InlineData("2026-12-14", true)]
    [InlineData("2026-12-15", true)]
    [InlineData("2026-12-16", false)]
    public void ABalance_IsFinalThroughTheLockedDateAndNotAfter(string asOf, bool expected) =>
        Assert.Equal(expected, new AccountBalance(new DateOnly(2026, 12, int.Parse(asOf[^2..], System.Globalization.CultureInfo.InvariantCulture)), new DateOnly(2026, 12, 15), []).IsFinal);

    [Fact]
    public void ABalance_OfALedgerWithNoLock_IsNeverFinal() =>
        Assert.False(new AccountBalance(new DateOnly(2000, 1, 1), null, []).IsFinal);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static BalanceStore Store() =>
        new(
            new CoreDbContext(CoreDbContext.CreateOptions("Host=unused"), new TenantId(Guid.NewGuid())),
            new AppendSettings(),
            NullLogger<BalanceStore>.Instance);
}
