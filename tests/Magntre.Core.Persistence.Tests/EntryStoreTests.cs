using System.Buffers.Binary;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Magntre.Core.Persistence.Tests;

public class EntryStoreTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 9, 30, 0, 123, TimeSpan.Zero);
    private static readonly TimeSpan SubMillisecond = TimeSpan.FromTicks(9876);
    private static readonly DateOnly Posted = new(2026, 12, 18);

    [Fact]
    public async Task Append_ValidEntry_StoresTheEntryAndItsLinesInTheOrderSent()
    {
        var cancel = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        var ledger = Guid.NewGuid();
        var debited = Guid.NewGuid();
        var credited = Guid.NewGuid();
        await database.ExecuteAsync(
            """
            INSERT INTO ledgers (tenant_id, id, created_at) VALUES (@tenant, @ledger, now());
            INSERT INTO accounts (tenant_id, ledger_id, id, created_at) VALUES (@tenant, @ledger, @debited, now()), (@tenant, @ledger, @credited, now());
            """,
            TestCluster.MigratorRole,
            new TenantId(tenant),
            ("tenant", tenant),
            ("ledger", ledger),
            ("debited", debited),
            ("credited", credited));
        var usd = CurrencyCode.Parse("USD");
        await using var context = database.Context(TestCluster.ServerRole, new TenantId(tenant));
        var store = new EntryStore(context, new FixedTimeProvider(Now + SubMillisecond), new EntrySettings());

        var result = await store.AppendAsync(
            new LedgerId(ledger),
            new ExternalId("INV-1"),
            Posted,
            [
                new EntryLine(new AccountId(credited), new Money(250, usd), Side.Credit),
                new EntryLine(new AccountId(debited), new Money(250, usd), Side.Debit),
            ],
            cancel);

        var appended = Assert.IsType<Appended>(result);
        Assert.Equal(Now, appended.Entry.CreatedAt);
        Assert.Equal(7, appended.Entry.Id.Value.Version);
        Assert.Equal(Now.ToUnixTimeMilliseconds(), UnixMilliseconds(appended.Entry.Id.Value));
        var entries = await database.QueryAsync($"SELECT id, external_id, posting_date, created_at FROM entries WHERE tenant_id = '{tenant}'");
        var entry = Assert.Single(entries);
        Assert.Equal(new object[] { appended.Entry.Id.Value, "INV-1", Posted, Now.UtcDateTime }, entry);
        var lines = await database.QueryAsync($"SELECT position, account_id, amount, currency, side FROM lines WHERE tenant_id = '{tenant}' ORDER BY position");
        Assert.Equal(
            [
                new object[] { 0, credited, 250L, "USD", (short)2 },
                new object[] { 1, debited, 250L, "USD", (short)1 },
            ],
            lines);
    }

    [Fact]
    public async Task Append_SameExternalIdTwice_FailsOnTheUniqueIndexUntilRepeatsAreAnswered()
    {
        var cancel = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        var ledger = Guid.NewGuid();
        var debited = Guid.NewGuid();
        var credited = Guid.NewGuid();
        await database.ExecuteAsync(
            """
            INSERT INTO ledgers (tenant_id, id, created_at) VALUES (@tenant, @ledger, now());
            INSERT INTO accounts (tenant_id, ledger_id, id, created_at) VALUES (@tenant, @ledger, @debited, now()), (@tenant, @ledger, @credited, now());
            """,
            TestCluster.MigratorRole,
            new TenantId(tenant),
            ("tenant", tenant),
            ("ledger", ledger),
            ("debited", debited),
            ("credited", credited));
        var usd = CurrencyCode.Parse("USD");
        EntryLine[] lines =
        [
            new EntryLine(new AccountId(debited), new Money(5, usd), Side.Debit),
            new EntryLine(new AccountId(credited), new Money(5, usd), Side.Credit),
        ];
        await using var context = database.Context(TestCluster.ServerRole, new TenantId(tenant));
        var store = new EntryStore(context, new FixedTimeProvider(Now), new EntrySettings());
        await store.AppendAsync(new LedgerId(ledger), new ExternalId("same"), Posted, lines, cancel);

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() =>
            store.AppendAsync(new LedgerId(ledger), new ExternalId("same"), Posted, lines, cancel));

        var cause = Assert.IsType<PostgresException>(failure.InnerException);
        Assert.Equal("23505", cause.SqlState);
        Assert.Equal("ux_entries_external_id", cause.ConstraintName);
    }

    [Fact]
    public async Task Append_AfterAFailedAppendOnTheSameContext_DoesNotPostTheFailedEntryAgain()
    {
        var cancel = TestContext.Current.CancellationToken;
        var tenant = Guid.NewGuid();
        var ledger = Guid.NewGuid();
        var debited = Guid.NewGuid();
        var credited = Guid.NewGuid();
        await database.ExecuteAsync(
            """
            INSERT INTO ledgers (tenant_id, id, created_at) VALUES (@tenant, @ledger, now());
            INSERT INTO accounts (tenant_id, ledger_id, id, created_at) VALUES (@tenant, @ledger, @debited, now()), (@tenant, @ledger, @credited, now());
            """,
            TestCluster.MigratorRole,
            new TenantId(tenant),
            ("tenant", tenant),
            ("ledger", ledger),
            ("debited", debited),
            ("credited", credited));
        var usd = CurrencyCode.Parse("USD");
        await using var context = database.Context(TestCluster.ServerRole, new TenantId(tenant));
        var store = new EntryStore(context, new FixedTimeProvider(Now), new EntrySettings());
        EntryLine[] Lines(Guid account) =>
        [
            new EntryLine(new AccountId(account), new Money(5, usd), Side.Debit),
            new EntryLine(new AccountId(credited), new Money(5, usd), Side.Credit),
        ];

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() =>
            store.AppendAsync(new LedgerId(ledger), new ExternalId("failed"), Posted, Lines(Guid.NewGuid()), cancel));
        var cause = Assert.IsType<PostgresException>(failure.InnerException);
        Assert.Equal("23503", cause.SqlState);
        Assert.Equal("FK_lines_accounts_tenant_id_ledger_id_account_id", cause.ConstraintName);
        await store.AppendAsync(new LedgerId(ledger), new ExternalId("kept"), Posted, Lines(debited), cancel);

        var stored = await database.ColumnAsync($"SELECT external_id FROM entries WHERE tenant_id = '{tenant}'");
        Assert.Equal(["kept"], stored);
    }

    private const int TimestampShift = 16;

    private static long UnixMilliseconds(Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes, bigEndian: true, out _);
        return BinaryPrimitives.ReadInt64BigEndian(bytes) >> TimestampShift;
    }
}
