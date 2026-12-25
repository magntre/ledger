using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public class PeriodLockTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Through = new(2026, 12, 15);
    private static readonly CurrencyCode Usd = CurrencyCode.Parse("USD");
    private static readonly AppendSettings Patient = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));

    [Theory]
    [InlineData(10)]
    [InlineData(14)]
    [InlineData(15)]
    public async Task Append_OnOrBeforeTheLockedDate_IsRefusedWithTheLockedDateAndStoresNothing(int day)
    {
        var books = await BooksAsync();
        await LockAsync(books, Through);
        var logger = new CapturingLogger();

        var result = await AppendAsync(books, "A", new DateOnly(2026, 12, day), logger);

        Assert.Equal(new PeriodLocked(Through), result);
        Assert.Equal([25], logger.EventIds);
        Assert.Equal("0", await EntryCountAsync(books));
    }

    [Fact]
    public async Task Append_TheDayAfterTheLockedDate_IsStored()
    {
        var books = await BooksAsync();
        await LockAsync(books, Through);

        var result = await AppendAsync(books, "A", Through.AddDays(1));

        Assert.IsType<Appended>(result);
    }

    [Fact]
    public async Task Reversal_OfAnEntryInALockedPeriod_IsStoredWhenDatedAfterTheLock()
    {
        var books = await BooksAsync();
        var original = Assert.IsType<Appended>(await AppendAsync(books, "original", Through.AddDays(-1))).Entry;
        await LockAsync(books, Through);
        await using var context = Context(books);
        var store = EntryStores.Create(context, new FixedTimeProvider(Now));
        EntryLine[] mirrored = [.. books.Lines().Select(line => new EntryLine(line.Account, line.Money, line.Side == Side.Debit ? Side.Credit : Side.Debit))];

        var notAMirror = await store.AppendAsync(books.Ledger, new ExternalId("undo"), Through, books.Lines(), original.Id, Cancel);
        var locked = await store.AppendAsync(books.Ledger, new ExternalId("undo"), Through, mirrored, original.Id, Cancel);
        var open = await store.AppendAsync(books.Ledger, new ExternalId("undo"), Through.AddDays(1), mirrored, original.Id, Cancel);

        Assert.Equal(new LinesDoNotMirror(), notAMirror);
        Assert.Equal(new PeriodLocked(Through), locked);
        Assert.IsType<Appended>(open);
    }

    [Fact]
    public async Task Append_ToALedgerWithNoLock_IsStoredWhateverItsDate()
    {
        var books = await BooksAsync();

        Assert.IsType<Appended>(await AppendAsync(books, "A", new DateOnly(2020, 1, 1)));
    }

    [Fact]
    public async Task Append_AfterTheLockMovedForward_IsRefusedUpToTheLatestDate()
    {
        var books = await BooksAsync();
        await LockAsync(books, Through);
        await LockAsync(books, Through.AddDays(3));

        Assert.Equal(new PeriodLocked(Through.AddDays(3)), await AppendAsync(books, "A", Through.AddDays(2)));
        Assert.Equal(new PeriodLocked(Through.AddDays(3)), await AppendAsync(books, "B", Through.AddDays(3)));
        Assert.IsType<Appended>(await AppendAsync(books, "C", Through.AddDays(4)));
    }

    [Fact]
    public async Task ALockAtTheUnsetDate_IsRejectedByTheDatabase()
    {
        var books = await BooksAsync();

        var error = await Assert.ThrowsAsync<PostgresException>(() => InsertLockAsync(books, "0001-01-01"));

        Assert.Equal("ck_ledger_locks_through_date", error.ConstraintName);
    }

    [Fact]
    public async Task Repeat_OfAnEntryStoredBeforeTheLock_IsStillAnsweredFromTheStoredEntry()
    {
        var books = await BooksAsync();
        var original = Assert.IsType<Appended>(await AppendAsync(books, "A", new DateOnly(2026, 12, 10)));
        await LockAsync(books, Through);

        var repeat = await AppendAsync(books, "A", new DateOnly(2026, 12, 10));

        Assert.Equal(new Replayed(original.Entry), repeat);
    }

    [Fact]
    public async Task Repeat_OfAStoredEntryWithAnotherDateInALockedPeriod_IsAConflictAndNotARefusal()
    {
        var books = await BooksAsync();
        var original = Assert.IsType<Appended>(await AppendAsync(books, "A", new DateOnly(2026, 12, 10)));
        await LockAsync(books, Through);

        var repeat = await AppendAsync(books, "A", new DateOnly(2026, 12, 11));

        Assert.Equal(new Conflict(original.Entry), repeat);
    }

    [Fact]
    public async Task AnEntryInALockedPeriod_IsRefusedForTheTableOwnerToo()
    {
        var books = await BooksAsync();
        await LockAsync(books, Through);
        await using var raw = await database.OpenAsync(TestCluster.MigratorRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);

        var error = await Assert.ThrowsAsync<PostgresException>(() => InsertRawEntryAsync(raw, transaction, books, "OWNER", "2026-12-10"));

        Assert.Equal("period_is_open", error.ConstraintName);
    }

    [Fact]
    public async Task Lock_MovesForwardOnlyAndAnEarlierOrEqualDateIsAnswered_AsAlreadyLocked()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();

        Assert.Equal(new Locked(Through), await LockAsync(books, Through, logger));
        Assert.Equal(new AlreadyLocked(Through), await LockAsync(books, Through, logger));
        Assert.Equal(new AlreadyLocked(Through), await LockAsync(books, Through.AddDays(-5), logger));
        Assert.Equal(new Locked(Through.AddDays(3)), await LockAsync(books, Through.AddDays(3), logger));

        Assert.Equal([51, 52, 52, 51], logger.EventIds);
        Assert.Equal(Through.AddDays(3), await Store(books).LockedThroughAsync(books.Ledger, Cancel));
        Assert.Equal("2", await LockCountAsync(books));
        Assert.Equal(
            ["plugin", "plugin"],
            await database.ColumnAsync($"SELECT created_by FROM ledger_locks WHERE ledger_id = '{books.Ledger.Value}'"));
    }

    [Fact]
    public async Task LockedThrough_OfALedgerWithNoLockOrNoLedger_IsNull()
    {
        var books = await BooksAsync();

        Assert.Null(await Store(books).LockedThroughAsync(books.Ledger, Cancel));
        Assert.Null(await Store(books).LockedThroughAsync(new LedgerId(Guid.NewGuid()), Cancel));
    }

    [Fact]
    public async Task Lock_OfALedgerTheTenantDoesNotHave_IsNoSuchLedger()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();

        var result = await LockAsync(books with { Ledger = new LedgerId(Guid.NewGuid()) }, Through, logger);

        Assert.Equal(new LockNoSuchLedger(), result);
        Assert.Equal([54], logger.EventIds);
    }

    [Fact]
    public async Task Lock_OfALedgerThatBelongsToAnotherTenant_IsNoSuchLedger()
    {
        var books = await BooksAsync();
        var stranger = books with { Tenant = new TenantId(Guid.NewGuid()) };

        Assert.Equal(new LockNoSuchLedger(), await LockAsync(stranger, Through));
        Assert.Null(await Store(books).LockedThroughAsync(books.Ledger, Cancel));
    }

    [Fact]
    public async Task ARetryOfAnEntryStoredWhileALockWaited_IsAnsweredFromTheStoredEntryAndNotRefused()
    {
        var books = await BooksAsync();
        var lockApplication = $"lock-{Guid.NewGuid()}";
        var retryApplication = $"retry-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawEntryAsync(raw, transaction, books, "RACE", "2026-12-10");
        await using var lockContext = Context(books, lockApplication);
        var locking = new PeriodLockStore(lockContext, Callers.Plugin, new FixedTimeProvider(Now), Patient, new CapturingLogger()).LockAsync(books.Ledger, Through, Cancel);
        await database.WaitUntilWaitingForALockAsync(lockApplication, locking);
        await using var retryContext = Context(books, retryApplication);

        var retrying = EntryStores.Create(retryContext, new FixedTimeProvider(Now), append: Patient)
            .AppendAsync(books.Ledger, new ExternalId("RACE"), new DateOnly(2026, 12, 10), books.Lines(), Cancel);
        await database.WaitUntilWaitingForALockAsync(retryApplication, retrying);
        Assert.False(retrying.IsCompleted);
        await transaction.CommitAsync(Cancel);

        Assert.Equal(new Locked(Through), await locking);
        Assert.IsType<Replayed>(await retrying);
    }

    [Fact]
    public async Task Lock_WhileAnAppendIsInFlight_WaitsForItAndThenLocks()
    {
        var books = await BooksAsync();
        var application = $"lock-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawEntryAsync(raw, transaction, books, "RACE", "2026-12-10");
        await using var context = Context(books, application);

        var locking = new PeriodLockStore(context, Callers.Plugin, new FixedTimeProvider(Now), Patient, new CapturingLogger()).LockAsync(books.Ledger, Through, Cancel);
        await database.WaitUntilWaitingForALockAsync(application, locking);
        Assert.False(locking.IsCompleted);
        await transaction.CommitAsync(Cancel);

        Assert.Equal(new Locked(Through), await locking);
        Assert.Equal("1", await EntryCountAsync(books));
    }

    [Fact]
    public async Task Append_WhileALockIsInFlight_WaitsForItAndThenIsRefused()
    {
        var books = await BooksAsync();
        var application = $"append-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawLockAsync(raw, transaction, books, "2026-12-15");
        await using var context = Context(books, application);

        var appending = EntryStores.Create(context, new FixedTimeProvider(Now), append: Patient)
            .AppendAsync(books.Ledger, new ExternalId("RACE"), new DateOnly(2026, 12, 10), books.Lines(), Cancel);
        await database.WaitUntilWaitingForALockAsync(application, appending);
        Assert.False(appending.IsCompleted);
        await transaction.CommitAsync(Cancel);

        Assert.Equal(new PeriodLocked(Through), await appending);
        Assert.Equal("0", await EntryCountAsync(books));
    }

    [Fact]
    public async Task TwoLocksMadeAtOnce_LeaveTheLaterDateAsTheCurrentLock()
    {
        var books = await BooksAsync();

        var results = await Task.WhenAll(LockAsync(books, Through), LockAsync(books, Through.AddDays(3)));

        Assert.Contains(results, result => result == new Locked(Through.AddDays(3)));
        Assert.All(results, result => Assert.True(result is Locked or AlreadyLocked));
        Assert.Equal(Through.AddDays(3), await Store(books).LockedThroughAsync(books.Ledger, Cancel));
    }

    [Fact]
    public async Task AnEarlierLock_ThatWaitedForALaterOne_IsAnsweredAsAlreadyLockedAndNotInserted()
    {
        var books = await BooksAsync();
        var application = $"earlier-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawLockAsync(raw, transaction, books, "2026-12-18");
        await using var context = Context(books, application);

        var earlier = new PeriodLockStore(context, Callers.Plugin, new FixedTimeProvider(Now), Patient, new CapturingLogger()).LockAsync(books.Ledger, Through, Cancel);
        await database.WaitUntilWaitingForALockAsync(application, earlier);
        Assert.False(earlier.IsCompleted);
        await transaction.CommitAsync(Cancel);

        Assert.Equal(new AlreadyLocked(Through.AddDays(3)), await earlier);
        Assert.Equal("1", await LockCountAsync(books));
    }

    [Fact]
    public async Task Lock_ThatWaitsPastTheLockTimeout_IsBusy()
    {
        var books = await BooksAsync();
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawEntryAsync(raw, transaction, books, "RACE", "2026-12-10");
        await using var context = Context(books);
        var quick = new AppendSettings(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        var logger = new CapturingLogger();

        var result = await new PeriodLockStore(context, Callers.Plugin, new FixedTimeProvider(Now), quick, logger).LockAsync(books.Ledger, Through, Cancel);

        Assert.Equal(new LockBusy(), result);
        Assert.Equal([53], logger.EventIds);
    }

    [Fact]
    public async Task AnEarlierLockInsertedBehindTheStoresBack_IsRejectedByTheDatabase()
    {
        var books = await BooksAsync();
        await InsertLockAsync(books, "2026-12-15");

        var error = await Assert.ThrowsAsync<PostgresException>(() => InsertLockAsync(books, "2026-12-10"));
        var equal = await Assert.ThrowsAsync<PostgresException>(() => InsertLockAsync(books, "2026-12-15"));

        Assert.Equal("lock_moves_forward", error.ConstraintName);
        Assert.Equal("lock_moves_forward", equal.ConstraintName);
    }

    [Fact]
    public async Task ALockRow_CannotBeChangedOrRemovedByTheServerRole()
    {
        var books = await BooksAsync();
        await InsertLockAsync(books, "2026-12-15");

        var update = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteAsync("UPDATE ledger_locks SET through_date = '2026-01-01'", TestCluster.ServerRole, books.Tenant));
        var delete = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteAsync("DELETE FROM ledger_locks", TestCluster.ServerRole, books.Tenant));

        Assert.Equal(["42501", "42501"], [update.SqlState, delete.SqlState]);
    }

    [Theory]
    [InlineData("UPDATE ledger_locks SET through_date = '2026-01-01'")]
    [InlineData("DELETE FROM ledger_locks")]
    [InlineData("TRUNCATE ledger_locks")]
    public async Task ALockRow_CannotBeChangedRemovedOrTruncatedEvenByTheOwner(string statement)
    {
        var books = await BooksAsync();
        await InsertLockAsync(books, "2026-12-15");

        var error = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteAsync(statement, TestCluster.MigratorRole, books.Tenant));

        Assert.Equal("journal_is_append_only", error.ConstraintName);
    }

    [Fact]
    public async Task ALockInARepeatableReadTransaction_IsRefusedBecauseItCouldReadAStaleLock()
    {
        var books = await BooksAsync();
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, Cancel);

        var error = await Assert.ThrowsAsync<PostgresException>(() => InsertRawLockAsync(raw, transaction, books, "2026-12-15"));

        Assert.Equal("period_lock_needs_read_committed", error.ConstraintName);
    }

    [Fact]
    public async Task ALockOfOneLedger_DoesNotRefuseEntriesOfAnotherLedgerOfTheSameTenant()
    {
        var books = await BooksAsync();
        var other = books with { Ledger = new LedgerId(Guid.NewGuid()), Debited = Guid.NewGuid(), Credited = Guid.NewGuid() };
        await database.ExecuteAsync(
            """
            INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES (@tenant, @ledger, gen_random_uuid()::text, now(), 'seed');
            INSERT INTO accounts (tenant_id, ledger_id, id, external_id, balance_rule, created_at, created_by) VALUES (@tenant, @ledger, @debited, 'debited', 1, now(), 'seed'), (@tenant, @ledger, @credited, 'credited', 1, now(), 'seed');
            """,
            TestCluster.MigratorRole,
            books.Tenant,
            ("tenant", other.Tenant.Value),
            ("ledger", other.Ledger.Value),
            ("debited", other.Debited),
            ("credited", other.Credited));
        await LockAsync(books, Through);

        Assert.Equal(new PeriodLocked(Through), await AppendAsync(books, "A", new DateOnly(2026, 12, 10)));
        Assert.IsType<Appended>(await AppendAsync(other, "A", new DateOnly(2026, 12, 10)));
        Assert.Null(await Store(other).LockedThroughAsync(other.Ledger, Cancel));
    }

    [Fact]
    public async Task ALockOfOneTenant_IsInvisibleToAnotherAndCannotBeWrittenForIt()
    {
        var books = await BooksAsync();
        await LockAsync(books, Through);
        var stranger = books with { Tenant = new TenantId(Guid.NewGuid()) };

        Assert.Equal("1", await VisibleLockCountAsync(books.Tenant));
        Assert.Equal("0", await VisibleLockCountAsync(stranger.Tenant));
        Assert.Equal(Through, await Store(books).LockedThroughAsync(books.Ledger, Cancel));
        Assert.Null(await Store(stranger).LockedThroughAsync(books.Ledger, Cancel));

        var forged = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteAsync(
            $"INSERT INTO ledger_locks (tenant_id, ledger_id, through_date, created_at, created_by) VALUES ('{books.Tenant.Value}', '{books.Ledger.Value}', '2026-12-16', now(), 'seed')",
            TestCluster.ServerRole,
            stranger.Tenant));
        Assert.Equal("42501", forged.SqlState);
    }

    [Fact]
    public async Task ARefusedEntry_CanBeSentAgainWithALaterDateUnderTheSameKey()
    {
        var books = await BooksAsync();
        await LockAsync(books, Through);

        Assert.Equal(new PeriodLocked(Through), await AppendAsync(books, "A", new DateOnly(2026, 12, 10)));
        Assert.Equal(new PeriodLocked(Through), await AppendAsync(books, "A", new DateOnly(2026, 12, 10)));
        Assert.IsType<Appended>(await AppendAsync(books, "A", Through.AddDays(1)));
    }

    [Fact]
    public async Task Lock_ThroughExactlyYesterday_IsAccepted()
    {
        var books = await BooksAsync();

        Assert.Equal(new Locked(new DateOnly(2026, 12, 21)), await LockAsync(books, new DateOnly(2026, 12, 21)));
    }

    [Fact]
    public async Task AnEntryInARepeatableReadTransaction_IsRefusedBecauseItCouldReadAStaleLock()
    {
        var books = await BooksAsync();
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, Cancel);

        var error = await Assert.ThrowsAsync<PostgresException>(() => InsertRawEntryAsync(raw, transaction, books, "RR", "2026-12-18"));

        Assert.Equal("period_lock_needs_read_committed", error.ConstraintName);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private LedgerDbContext Context(Books books, string? application = null)
    {
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString(TestCluster.ServerRole));
        if (application is not null)
        {
            connection.ApplicationName = application;
        }

        return new LedgerDbContext(LedgerDbContext.CreateOptions(connection.ConnectionString), books.Tenant);
    }

    private PeriodLockStore Store(Books books, CapturingLogger? logger = null) =>
        new(Context(books), Callers.Plugin, new FixedTimeProvider(Now), Patient, logger ?? new CapturingLogger());

    private Task<LockResult> LockAsync(Books books, DateOnly through, CapturingLogger? logger = null) =>
        Store(books, logger).LockAsync(books.Ledger, through, Cancel);

    private async Task<AppendResult> AppendAsync(Books books, string key, DateOnly posted, CapturingLogger? logger = null)
    {
        await using var context = Context(books);
        return await EntryStores.Create(context, new FixedTimeProvider(Now), logger: logger)
            .AppendAsync(books.Ledger, new ExternalId(key), posted, books.Lines(), Cancel);
    }

    private async Task<Books> BooksAsync()
    {
        var books = new Books(new TenantId(Guid.NewGuid()), new LedgerId(Guid.NewGuid()), Guid.NewGuid(), Guid.NewGuid());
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

    private Task<long> InsertLockAsync(Books books, string through) =>
        database.ExecuteAsync(
            $"INSERT INTO ledger_locks (tenant_id, ledger_id, through_date, created_at, created_by) VALUES (@tenant, @ledger, '{through}', now(), 'seed')",
            TestCluster.ServerRole,
            books.Tenant,
            ("tenant", books.Tenant.Value),
            ("ledger", books.Ledger.Value));

    private async Task<string> EntryCountAsync(Books books) =>
        (string)(await database.QueryAsync($"SELECT count(*)::text FROM entries WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}'"))[0][0]!;

    private async Task<string> VisibleLockCountAsync(TenantId tenant)
    {
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await using var count = new NpgsqlCommand(
            "SELECT set_config('app.tenant_id', @tenant::text, true); SELECT count(*)::text FROM ledger_locks",
            raw,
            transaction);
        count.Parameters.AddWithValue("tenant", tenant.Value);
        await using var reader = await count.ExecuteReaderAsync(Cancel);
        await reader.NextResultAsync(Cancel);
        await reader.ReadAsync(Cancel);
        return reader.GetString(0);
    }

    private async Task<string> LockCountAsync(Books books) =>
        (string)(await database.QueryAsync($"SELECT count(*)::text FROM ledger_locks WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}'"))[0][0]!;

    private static async Task InsertRawEntryAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Books books, string key, string posted)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT set_config('app.tenant_id', @tenant::text, true);
            INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by)
            VALUES (@tenant, @ledger, @id, @key, '{posted}', now(), 'seed');
            INSERT INTO lines (tenant_id, ledger_id, entry_id, position, account_id, amount, currency, side)
            VALUES (@tenant, @ledger, @id, 0, @debited, 5, 'USD', 1), (@tenant, @ledger, @id, 1, @credited, 5, 'USD', 2);
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", books.Tenant.Value);
        command.Parameters.AddWithValue("ledger", books.Ledger.Value);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("debited", books.Debited);
        command.Parameters.AddWithValue("credited", books.Credited);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task InsertRawLockAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Books books, string through)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT set_config('app.tenant_id', @tenant::text, true);
            INSERT INTO ledger_locks (tenant_id, ledger_id, through_date, created_at, created_by) VALUES (@tenant, @ledger, '{through}', now(), 'seed');
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", books.Tenant.Value);
        command.Parameters.AddWithValue("ledger", books.Ledger.Value);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private sealed record Books(TenantId Tenant, LedgerId Ledger, Guid Debited, Guid Credited)
    {
        public EntryLine[] Lines() =>
        [
            new EntryLine(new AccountId(Debited), new Money(5, Usd), Side.Debit),
            new EntryLine(new AccountId(Credited), new Money(5, Usd), Side.Credit),
        ];
    }
}
