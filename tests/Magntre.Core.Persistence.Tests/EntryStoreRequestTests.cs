namespace Magntre.Core.Persistence.Tests;

public class EntryStoreRequestTests
{
    private static readonly DateOnly Posted = new(2026, 12, 19);

    [Fact]
    public async Task Append_UnbalancedEntry_ThrowsBeforeAnyDatabaseWork()
    {
        var usd = CurrencyCode.Parse("USD");
        await using var context = new CoreDbContext(CoreDbContext.CreateOptions("Host=unused"), new TenantId(Guid.NewGuid()));
        var store = new EntryStore(context, TimeProvider.System, new EntrySettings());

        var error = await Assert.ThrowsAsync<EntryRejectedException>(() => store.AppendAsync(
            new LedgerId(Guid.NewGuid()),
            new ExternalId("a"),
            Posted,
            [
                new EntryLine(new AccountId(Guid.NewGuid()), new Money(10, usd), Side.Debit),
                new EntryLine(new AccountId(Guid.NewGuid()), new Money(9, usd), Side.Credit),
            ],
            TestContext.Current.CancellationToken));

        Assert.Equal(EntryRejectionReason.Unbalanced, error.Reason);
    }

    [Fact]
    public async Task Append_UnsetPostingDate_ThrowsBeforeAnyDatabaseWork()
    {
        await using var context = new CoreDbContext(CoreDbContext.CreateOptions("Host=unused"), new TenantId(Guid.NewGuid()));
        var store = new EntryStore(context, TimeProvider.System, new EntrySettings());

        await Assert.ThrowsAsync<ArgumentException>(() => store.AppendAsync(
            new LedgerId(Guid.NewGuid()),
            new ExternalId("a"),
            default,
            [],
            TestContext.Current.CancellationToken));
    }
}
