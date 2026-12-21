using Npgsql;

namespace Magntre.Core.Persistence.Tests;

public class EntryStoreReplayTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private static readonly DateTimeOffset First = new(2026, 12, 19, 9, 30, 0, 123, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = First.AddHours(5);
    private static readonly DateOnly Posted = new(2026, 12, 18);
    private static readonly CurrencyCode Usd = CurrencyCode.Parse("USD");
    private static readonly AppendSettings Patient = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));

    [Fact]
    public async Task Repeat_WithTheSameContent_ReturnsTheOriginalEntryAndStoresNothing()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();
        await using var context = Context(books);
        var original = Assert.IsType<Appended>(await Store(context, First).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel));

        var repeat = await Store(context, Later, logger).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel);

        Assert.Equal(new Replayed(original.Entry), repeat);
        Assert.Equal([21], logger.EventIds);
        var message = Assert.Single(logger.Messages);
        Assert.Contains(books.Tenant.Value.ToString(), message);
        Assert.Contains(books.Ledger.Value.ToString(), message);
        Assert.Contains(original.Entry.Id.Value.ToString(), message);
        Assert.DoesNotContain("INV-1", message);
        Assert.Equal(["1 2"], await Counts(books));
    }

    [Fact]
    public async Task Repeat_WithADifferentAmount_IsAConflictAndStoresNothing()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();
        await using var context = Context(books);
        var original = Assert.IsType<Appended>(await Store(context, First).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel));

        var repeat = await Store(context, Later, logger).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(6), Cancel);

        Assert.Equal(new Conflict(original.Entry), repeat);
        Assert.Equal([22], logger.EventIds);
        Assert.Contains(original.Entry.Id.Value.ToString(), Assert.Single(logger.Messages));
        Assert.Equal(["1 2"], await Counts(books));
    }

    [Fact]
    public async Task Repeat_OfAMixedCurrencyEntry_IsAReplayOnlyWithEachLineInItsCurrency()
    {
        var books = await BooksAsync();
        await using var context = Context(books);
        var eur = CurrencyCode.Parse("EUR");
        EntryLine[] Mixed(CurrencyCode firstPair, CurrencyCode secondPair) =>
        [
            new EntryLine(new AccountId(books.Debited), new Money(5, firstPair), Side.Debit),
            new EntryLine(new AccountId(books.Credited), new Money(5, firstPair), Side.Credit),
            new EntryLine(new AccountId(books.Debited), new Money(7, secondPair), Side.Debit),
            new EntryLine(new AccountId(books.Credited), new Money(7, secondPair), Side.Credit),
        ];
        var original = Assert.IsType<Appended>(await Store(context, First)
            .AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, Mixed(Usd, eur), Cancel));

        var same = await Store(context, Later).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, Mixed(Usd, eur), Cancel);
        var swapped = await Store(context, Later).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, Mixed(eur, Usd), Cancel);

        Assert.Equal(new Replayed(original.Entry), same);
        Assert.Equal(new Conflict(original.Entry), swapped);
    }

    [Fact]
    public async Task Repeat_WithADifferentLineCount_IsAConflict()
    {
        var books = await BooksAsync();
        await using var context = Context(books);
        var original = Assert.IsType<Appended>(await Store(context, First).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel));
        EntryLine[] more = [.. books.Lines(), .. books.Lines()];

        var repeat = await Store(context, Later).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, more, Cancel);

        Assert.Equal(new Conflict(original.Entry), repeat);
    }

    [Fact]
    public async Task Repeat_WithAnotherPostingDate_IsAConflict()
    {
        var books = await BooksAsync();
        await using var context = Context(books);
        var original = Assert.IsType<Appended>(await Store(context, First).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel));

        var repeat = await Store(context, Later).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted.AddDays(1), books.Lines(), Cancel);

        Assert.Equal(new Conflict(original.Entry), repeat);
    }

    [Fact]
    public async Task Repeat_OfAnEntryStoredUnderALargerLimit_IsStillAnsweredAsARepeat()
    {
        var books = await BooksAsync();
        await using var context = Context(books);
        EntryLine[] four = [.. books.Lines(), .. books.Lines()];
        var original = Assert.IsType<Appended>(await Store(context, First, entry: new EntrySettings { MaxLines = 4 })
            .AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, four, Cancel));
        var tighter = Store(context, Later, entry: new EntrySettings { MaxLines = 2 });

        var repeat = await tighter.AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, four, Cancel);
        var fresh = await Assert.ThrowsAsync<EntryRejectedException>(() =>
            tighter.AppendAsync(books.Ledger, new ExternalId("INV-2"), Posted, four, Cancel));

        Assert.Equal(new Replayed(original.Entry), repeat);
        Assert.Equal(EntryRejectionReason.TooManyLines, fresh.Reason);
        Assert.Equal(["1 4"], await Counts(books));
    }

    [Fact]
    public async Task SameExternalId_InAnotherLedgerOfTheTenant_IsANewEntry()
    {
        var books = await BooksAsync();
        var other = await BooksAsync(books.Tenant);
        await using var context = Context(books);
        var store = Store(context, First);
        var original = Assert.IsType<Appended>(await store.AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel));

        var elsewhere = await store.AppendAsync(other.Ledger, new ExternalId("INV-1"), Posted, other.Lines(), Cancel);

        var appended = Assert.IsType<Appended>(elsewhere);
        Assert.NotEqual(original.Entry.Id, appended.Entry.Id);
        Assert.Equal(["1 2"], await Counts(books));
        Assert.Equal(["1 2"], await Counts(other));
    }

    [Fact]
    public async Task SameExternalId_InAnotherTenant_IsANewEntryAndTheFirstIsUntouched()
    {
        var books = await BooksAsync();
        var other = await BooksAsync();
        await using var mine = Context(books);
        await using var theirs = Context(other);
        var original = Assert.IsType<Appended>(await Store(mine, First).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel));

        var elsewhere = await Store(theirs, Later).AppendAsync(other.Ledger, new ExternalId("INV-1"), Posted, other.Lines(), Cancel);

        var appended = Assert.IsType<Appended>(elsewhere);
        Assert.NotEqual(original.Entry.Id, appended.Entry.Id);
        Assert.Equal(["1 2"], await Counts(books));
        Assert.Equal(["1 2"], await Counts(other));
    }

    [Fact]
    public async Task Append_ToALedgerOfAnotherTenant_NeverSeesItsEntries()
    {
        var books = await BooksAsync();
        var other = await BooksAsync();
        await using var mine = Context(books);
        await using var theirs = Context(other);
        await Store(mine, First).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel);

        var failure = await Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(() =>
            Store(theirs, Later).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel));

        Assert.Equal("23503", Assert.IsType<PostgresException>(failure.InnerException).SqlState);
        Assert.Equal(["1 2"], await Counts(books));
    }

    [Fact]
    public async Task Race_WhenTheOtherAppendCommitsTheSameContent_IsAnsweredAsARepeatOfIt()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();

        var (result, rawId) = await RaceAsync(books, rawAmount: 5, commit: true, logger);

        var replayed = Assert.IsType<Replayed>(result);
        Assert.Equal(rawId, replayed.Entry.Id.Value);
        Assert.Equal([23, 21], logger.EventIds);
        Assert.Equal(["1 2"], await Counts(books));
    }

    [Fact]
    public async Task Race_WhenTheOtherAppendCommitsDifferentContent_IsAConflictWithIt()
    {
        var books = await BooksAsync();

        var (result, rawId) = await RaceAsync(books, rawAmount: 6, commit: true, new CapturingLogger());

        var conflict = Assert.IsType<Conflict>(result);
        Assert.Equal(rawId, conflict.Entry.Id.Value);
        Assert.Equal(["1 2"], await Counts(books));
    }

    [Fact]
    public async Task Race_WhenTheOtherAppendRollsBack_AppendsTheEntry()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();

        var (result, rawId) = await RaceAsync(books, rawAmount: 6, commit: false, logger);

        var appended = Assert.IsType<Appended>(result);
        Assert.NotEqual(rawId, appended.Entry.Id.Value);
        Assert.Empty(logger.EventIds);
        Assert.Equal(["1 2"], await Counts(books));
    }

    [Fact]
    public async Task Append_WhileAnotherTransactionHoldsTheKey_IsBusyOnceTheLockTimeoutPasses()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawEntryAsync(raw, transaction, books, Guid.CreateVersion7(), amount: 5);
        await using var context = Context(books);
        var quick = new AppendSettings(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

        var result = await Store(context, First, logger, append: quick)
            .AppendAsync(books.Ledger, new ExternalId("RACE"), Posted, books.Lines(), Cancel);

        Assert.Equal(new Busy(), result);
        Assert.Equal([24], logger.EventIds);
        await transaction.RollbackAsync(Cancel);
        Assert.Equal(["0 0"], await Counts(books));
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private CoreDbContext Context(Books books) => database.Context(TestCluster.ServerRole, books.Tenant);

    private static EntryStore Store(
        CoreDbContext context,
        DateTimeOffset now,
        CapturingLogger? logger = null,
        EntrySettings? entry = null,
        AppendSettings? append = null) =>
        EntryStores.Create(context, new FixedTimeProvider(now), entry, append, logger);

    private async Task<Books> BooksAsync(TenantId? tenant = null)
    {
        var books = new Books(tenant ?? new TenantId(Guid.NewGuid()), new LedgerId(Guid.NewGuid()), Guid.NewGuid(), Guid.NewGuid());
        await database.ExecuteAsync(
            """
            INSERT INTO ledgers (tenant_id, id, created_at) VALUES (@tenant, @ledger, now());
            INSERT INTO accounts (tenant_id, ledger_id, id, created_at) VALUES (@tenant, @ledger, @debited, now()), (@tenant, @ledger, @credited, now());
            """,
            TestCluster.MigratorRole,
            books.Tenant,
            ("tenant", books.Tenant.Value),
            ("ledger", books.Ledger.Value),
            ("debited", books.Debited),
            ("credited", books.Credited));
        return books;
    }

    private async Task<List<string>> Counts(Books books) =>
        (await database.QueryAsync(
            $"""
            SELECT (SELECT count(*) FROM entries WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}')
                   || ' ' || (SELECT count(*) FROM lines WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}')
            """))
        .Select(row => (string)row[0]!)
        .ToList();

    private async Task<(AppendResult Result, Guid RawId)> RaceAsync(Books books, long rawAmount, bool commit, CapturingLogger logger)
    {
        var rawId = Guid.CreateVersion7();
        var application = $"race-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawEntryAsync(raw, transaction, books, rawId, rawAmount);
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString(TestCluster.ServerRole)) { ApplicationName = application };
        await using var context = new CoreDbContext(CoreDbContext.CreateOptions(connection.ConnectionString), books.Tenant);

        var append = Store(context, First, logger, append: Patient)
            .AppendAsync(books.Ledger, new ExternalId("RACE"), Posted, books.Lines(), Cancel);
        await WaitUntilWaitingForALockAsync(application, append);
        if (commit)
        {
            await transaction.CommitAsync(Cancel);
        }
        else
        {
            await transaction.RollbackAsync(Cancel);
        }

        return (await append, rawId);
    }

    private async Task WaitUntilWaitingForALockAsync(string application, Task append)
    {
        for (var attempt = 0; attempt < 1000 && !append.IsCompleted; attempt++)
        {
            var waiting = await database.QueryAsync(
                $"SELECT 1 FROM pg_stat_activity WHERE application_name = '{application}' AND wait_event_type = 'Lock'");
            if (waiting.Count > 0)
            {
                return;
            }

            await Task.Delay(10, Cancel);
        }

        Assert.Fail("The append never waited for the lock held by the other transaction.");
    }

    private static async Task InsertRawEntryAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Books books, Guid id, long amount)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant::text, true);
            INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at)
            VALUES (@tenant, @ledger, @id, 'RACE', '2026-12-18', now());
            INSERT INTO lines (tenant_id, ledger_id, entry_id, position, account_id, amount, currency, side)
            VALUES (@tenant, @ledger, @id, 0, @debited, @amount, 'USD', 1), (@tenant, @ledger, @id, 1, @credited, @amount, 'USD', 2);
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", books.Tenant.Value);
        command.Parameters.AddWithValue("ledger", books.Ledger.Value);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("debited", books.Debited);
        command.Parameters.AddWithValue("credited", books.Credited);
        command.Parameters.AddWithValue("amount", amount);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private sealed record Books(TenantId Tenant, LedgerId Ledger, Guid Debited, Guid Credited)
    {
        public EntryLine[] Lines(long amount = 5) =>
        [
            new EntryLine(new AccountId(Debited), new Money(amount, Usd), Side.Debit),
            new EntryLine(new AccountId(Credited), new Money(amount, Usd), Side.Credit),
        ];
    }
}
