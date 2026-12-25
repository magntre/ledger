using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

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
        var key = new ExternalId("pay:0x" + new string('a', ExternalId.MaxLength - 6));
        await using var context = Context(books);
        var original = Assert.IsType<Appended>(await Store(context, First).AppendAsync(books.Ledger, key, Posted, books.Lines(), Cancel));

        var other = EntryStores.Create(context, new FixedTimeProvider(Later), logger: logger, caller: new CallerName("other"));

        var repeat = await other.AppendAsync(books.Ledger, key, Posted, books.Lines(), Cancel);

        Assert.Equal(new Replayed(original.Entry), repeat);
        Assert.Equal(
            ["plugin"],
            await database.ColumnAsync($"SELECT created_by FROM entries WHERE ledger_id = '{books.Ledger.Value}'"));
        Assert.Equal([21], logger.EventIds);
        var message = Assert.Single(logger.Messages);
        Assert.Contains(books.Tenant.Value.ToString(), message);
        Assert.Contains(books.Ledger.Value.ToString(), message);
        Assert.Contains(original.Entry.Id.Value.ToString(), message);
        Assert.DoesNotContain(key.Value, message);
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
        var token = CurrencyCode.Parse("TOKEN-NET_2");
        EntryLine[] Mixed(CurrencyCode firstPair, CurrencyCode secondPair) =>
        [
            new EntryLine(new AccountId(books.Debited), new Money(5, firstPair), Side.Debit),
            new EntryLine(new AccountId(books.Credited), new Money(5, firstPair), Side.Credit),
            new EntryLine(new AccountId(books.Debited), new Money(7, secondPair), Side.Debit),
            new EntryLine(new AccountId(books.Credited), new Money(7, secondPair), Side.Credit),
        ];
        var original = Assert.IsType<Appended>(await Store(context, First)
            .AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, Mixed(Usd, token), Cancel));

        var same = await Store(context, Later).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, Mixed(Usd, token), Cancel);
        var swapped = await Store(context, Later).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, Mixed(token, Usd), Cancel);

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

        var logger = new CapturingLogger();
        var result = await Store(theirs, Later, logger).AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, books.Lines(), Cancel);

        Assert.Equal(new AppendNoSuchLedger(), result);
        Assert.Equal([27], logger.EventIds);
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

    [Fact]
    public async Task Reversal_IsStoredAndReadFromBothSides_AndRefusedASecondTime()
    {
        var books = await BooksAsync();
        await using var context = Context(books);
        var store = Store(context, First);
        var original = Assert.IsType<Appended>(await store.AppendAsync(books.Ledger, new ExternalId("original"), Posted, books.Lines(), Cancel)).Entry;

        var reversal = Assert.IsType<Appended>(await store.AppendAsync(books.Ledger, new ExternalId("undo"), Posted, books.Mirrored(), original.Id, Cancel)).Entry;
        var repeat = await store.AppendAsync(books.Ledger, new ExternalId("undo"), Posted, books.Mirrored(), original.Id, Cancel);
        var withoutTheReference = await store.AppendAsync(books.Ledger, new ExternalId("undo"), Posted, books.Mirrored(), Cancel);
        var otherSides = await store.AppendAsync(books.Ledger, new ExternalId("other"), Posted, books.Mirrored(), reversal.Id, Cancel);
        var earlier = await store.AppendAsync(books.Ledger, new ExternalId("earlier"), Posted.AddDays(-1), books.Lines(), reversal.Id, Cancel);
        var again = await store.AppendAsync(books.Ledger, new ExternalId("again"), Posted, books.Mirrored(), original.Id, Cancel);
        var undoneAgain = await store.AppendAsync(books.Ledger, new ExternalId("other"), Posted, books.Lines(), reversal.Id, Cancel);
        var repeatAfterThat = await store.AppendAsync(books.Ledger, new ExternalId("undo"), Posted, books.Mirrored(), original.Id, Cancel);
        var reads = new EntryReadStore(context, new AppendSettings(), new CapturingLogger());
        var readOriginal = Assert.IsType<EntryFound>(await reads.ReadAsync(books.Ledger, original.Id, Cancel)).Entry;
        var readReversal = Assert.IsType<EntryFound>(await reads.ReadAsync(books.Ledger, reversal.Id, Cancel)).Entry;

        Assert.Equal(new Replayed(reversal), repeat);
        Assert.IsType<Conflict>(withoutTheReference);
        Assert.Equal(new LinesDoNotMirror(), otherSides);
        Assert.Equal(new DateBeforeReversedEntry(), earlier);
        Assert.IsType<Appended>(undoneAgain);
        Assert.Equal(new Replayed(reversal), repeatAfterThat);
        Assert.Equal(new AlreadyReversed(reversal.Id), again);
        Assert.Equal((null, reversal.Id), (readOriginal.Reverses, readOriginal.ReversedBy));
        Assert.Equal(original.Id, readReversal.Reverses);
        Assert.NotNull(readReversal.ReversedBy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reversal_OfAnEntryOfAnotherTenantOrLedger_FindsNoSuchEntry(bool sameTenant)
    {
        var books = await BooksAsync();
        var other = await BooksAsync(sameTenant ? books.Tenant : null);
        await using var otherContext = Context(other);
        var foreign = Assert.IsType<Appended>(await Store(otherContext, First).AppendAsync(other.Ledger, new ExternalId("theirs"), Posted, other.Lines(), Cancel)).Entry;
        await using var context = Context(books);

        var result = await Store(context, First).AppendAsync(books.Ledger, new ExternalId("undo"), Posted, books.Mirrored(), foreign.Id, Cancel);

        Assert.Equal(new NoSuchReversedEntry(), result);
    }

    [Fact]
    public async Task Race_WhenAnotherReversalOfTheSameEntryCommits_IsAlreadyReversedByIt()
    {
        var books = await BooksAsync();
        await using var context = Context(books);
        var original = Assert.IsType<Appended>(await Store(context, First).AppendAsync(books.Ledger, new ExternalId("original"), Posted, books.Lines(), Cancel)).Entry;
        var rawId = Guid.CreateVersion7();
        var application = $"race-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawEntryAsync(raw, transaction, books, rawId, 5, reverses: original.Id.Value);
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString(TestCluster.ServerRole)) { ApplicationName = application };
        await using var racing = new LedgerDbContext(LedgerDbContext.CreateOptions(connection.ConnectionString), books.Tenant);

        var append = Store(racing, First, append: Patient)
            .AppendAsync(books.Ledger, new ExternalId("undo"), Posted, books.Mirrored(), original.Id, Cancel);
        await database.WaitUntilWaitingForALockAsync(application, append);
        await transaction.CommitAsync(Cancel);

        Assert.Equal(new AlreadyReversed(new EntryId(rawId)), await append);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private LedgerDbContext Context(Books books) => database.Context(TestCluster.ServerRole, books.Tenant);

    private static EntryStore Store(
        LedgerDbContext context,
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
            INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES (@tenant, @ledger, gen_random_uuid()::text, now(), 'seed');
            INSERT INTO accounts (tenant_id, ledger_id, id, external_id, balance_rule, created_at, created_by) VALUES (@tenant, @ledger, @debited, 'debited', 1, now(), 'seed'), (@tenant, @ledger, @credited, 'credited', 1, now(), 'seed');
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
        await using var context = new LedgerDbContext(LedgerDbContext.CreateOptions(connection.ConnectionString), books.Tenant);

        var append = Store(context, First, logger, append: Patient)
            .AppendAsync(books.Ledger, new ExternalId("RACE"), Posted, books.Lines(), Cancel);
        await database.WaitUntilWaitingForALockAsync(application, append);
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

    private static async Task InsertRawEntryAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Books books, Guid id, long amount, Guid? reverses = null)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant::text, true);
            INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by, reverses_entry_id)
            VALUES (@tenant, @ledger, @id, 'RACE', '2026-12-18', now(), 'seed', @reverses);
            INSERT INTO lines (tenant_id, ledger_id, entry_id, position, account_id, amount, currency, side)
            VALUES (@tenant, @ledger, @id, 0, @debited, @amount, 'USD', @debitSide), (@tenant, @ledger, @id, 1, @credited, @amount, 'USD', @creditSide);
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", books.Tenant.Value);
        command.Parameters.AddWithValue("ledger", books.Ledger.Value);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("debited", books.Debited);
        command.Parameters.AddWithValue("credited", books.Credited);
        command.Parameters.AddWithValue("amount", amount);
        command.Parameters.AddWithValue("reverses", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)reverses ?? DBNull.Value);
        command.Parameters.AddWithValue("debitSide", reverses is null ? 1 : 2);
        command.Parameters.AddWithValue("creditSide", reverses is null ? 2 : 1);

        await command.ExecuteNonQueryAsync(Cancel);
    }

    private sealed record Books(TenantId Tenant, LedgerId Ledger, Guid Debited, Guid Credited)
    {
        public EntryLine[] Lines(long amount = 5) =>
        [
            new EntryLine(new AccountId(Debited), new Money(amount, Usd), Side.Debit),
            new EntryLine(new AccountId(Credited), new Money(amount, Usd), Side.Credit),
        ];

        public EntryLine[] Mirrored() =>
        [
            new EntryLine(new AccountId(Debited), new Money(5, Usd), Side.Credit),
            new EntryLine(new AccountId(Credited), new Money(5, Usd), Side.Debit),
        ];
    }
}
