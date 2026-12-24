using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public class BalanceRuleTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 10);
    private static readonly CurrencyCode Usd = CurrencyCode.Parse("USD");
    private static readonly CurrencyCode Tokn = CurrencyCode.Parse("TOKN");
    private static readonly AppendSettings Patient = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
    private static readonly AppendSettings Quick = new(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Spend_ToExactlyZero_IsStored_AndOneMore_IsRefusedWithTheAccountAndCurrency()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);
        var logger = new CapturingLogger();

        var toZero = await AppendAsync(books, "spend-1", Day, Spend(books, 100, Usd));
        var belowZero = await AppendAsync(books, "spend-2", Day, Spend(books, 1, Usd), logger);

        Assert.IsType<Appended>(toZero);
        Assert.Equal(new Overdrawn(books.Wallet, Usd), belowZero);
        Assert.Equal([26], logger.EventIds);
        Assert.DoesNotContain(books.Wallet.Value.ToString(), Assert.Single(logger.Messages));
        Assert.Equal("2", await EntryCountAsync(books));
    }

    [Fact]
    public async Task AnAccountWhoseDebitsCoverCredits_RefusesACreditBeyondItsDebits()
    {
        var books = await BooksAsync();
        await AppendAsync(books, "buy", Day, [Line(books.Holding, 50, Usd, Side.Debit), Line(books.Clearing, 50, Usd, Side.Credit)]);

        var toZero = await AppendAsync(books, "sell-1", Day, [Line(books.Holding, 50, Usd, Side.Credit), Line(books.Clearing, 50, Usd, Side.Debit)]);
        var belowZero = await AppendAsync(books, "sell-2", Day, [Line(books.Holding, 1, Usd, Side.Credit), Line(books.Clearing, 1, Usd, Side.Debit)]);

        Assert.IsType<Appended>(toZero);
        Assert.Equal(new Overdrawn(books.Holding, Usd), belowZero);
    }

    [Fact]
    public async Task AnAccountWithoutARule_GoesBelowZeroOnEitherSide()
    {
        var books = await BooksAsync();

        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await HoldAccountLockAsync(raw, transaction, books, books.Clearing);
        await HoldAccountLockAsync(raw, transaction, books, books.Other);

        Assert.IsType<Appended>(await AppendAsync(books, "a", Day, [Line(books.Clearing, 5, Usd, Side.Debit), Line(books.Other, 5, Usd, Side.Credit)], limits: Quick));
        Assert.IsType<Appended>(await AppendAsync(books, "b", Day, [Line(books.Clearing, 9, Usd, Side.Credit), Line(books.Other, 9, Usd, Side.Debit)], limits: Quick));
    }

    [Fact]
    public async Task AnEntryThatLowersTwoLimitedAccounts_IsRefusedWithTheOneThatGoesBelowZero()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);

        var result = await AppendAsync(books, "swap", Day, [Line(books.Wallet, 10, Usd, Side.Debit), Line(books.Holding, 10, Usd, Side.Credit)]);

        Assert.Equal(new Overdrawn(books.Holding, Usd), result);
    }

    [Fact]
    public async Task Spend_IsNotCoveredByTheSameAccountIdInAnotherLedgerOfTheTenant()
    {
        var books = await BooksAsync();
        var other = books with { Ledger = new LedgerId(Guid.NewGuid()) };
        await InsertBooksAsync(other);
        await DepositAsync(other, "deposit", 1000);

        Assert.Equal(new Overdrawn(books.Wallet, Usd), await AppendAsync(books, "spend", Day, Spend(books, 10, Usd)));
    }

    [Fact]
    public async Task BackDatedSpend_ThatTakesAnEarlierBalanceBelowZero_IsRefused_ThoughTheTotalStaysAboveIt()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);

        var earlier = await AppendAsync(books, "spend-early", Day.AddDays(-5), Spend(books, 50, Usd));
        var sameDay = await AppendAsync(books, "spend-same-day", Day, Spend(books, 50, Usd));

        Assert.Equal(new Overdrawn(books.Wallet, Usd), earlier);
        Assert.IsType<Appended>(sameDay);
    }

    [Fact]
    public async Task BackDatedSpend_ThatALaterSpendLeavesNoRoomFor_IsRefused_ThoughItsOwnDayCoversIt()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);
        Assert.IsType<Appended>(await AppendAsync(books, "spend-later", Day.AddDays(2), Spend(books, 100, Usd)));

        var between = await AppendAsync(books, "spend-between", Day.AddDays(1), Spend(books, 50, Usd));

        Assert.Equal(new Overdrawn(books.Wallet, Usd), between);
        var balance = Assert.IsType<BalanceRead>(await BalanceAsync(books, books.Wallet, Day.AddDays(2)));
        Assert.Equal(Int128.Zero, Assert.Single(balance.Balance.Currencies).Net);
    }

    [Fact]
    public async Task Spend_InTwoCurrencies_WhereOneGoesBelowZero_IsRefusedWithThatCurrency()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);

        var result = await AppendAsync(books, "spend", Day, [.. Spend(books, 50, Usd), .. Spend(books, 1, Tokn)]);

        Assert.Equal(new Overdrawn(books.Wallet, Tokn), result);
    }

    [Fact]
    public async Task TheLargestAmount_InAndOut_LeavesZero_AndOneMoreIsRefused()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", Int128.MaxValue);

        var all = await AppendAsync(books, "spend-all", Day, Spend(books, Int128.MaxValue, Usd));
        var more = await AppendAsync(books, "spend-more", Day, Spend(books, 1, Usd));

        Assert.IsType<Appended>(all);
        Assert.Equal(new Overdrawn(books.Wallet, Usd), more);
    }

    [Fact]
    public async Task Repeat_OfASpendThatWouldGoBelowZeroIfAppliedAgain_IsStillARepeat()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);
        Assert.IsType<Appended>(await AppendAsync(books, "spend", Day, Spend(books, 100, Usd)));

        Assert.IsType<Replayed>(await AppendAsync(books, "spend", Day, Spend(books, 100, Usd)));
        Assert.IsType<Conflict>(await AppendAsync(books, "spend", Day, Spend(books, 200, Usd)));
    }

    [Fact]
    public async Task ARefusedSpend_CanBeSentAgainUnderTheSameKeyOnceTheAccountIsCredited()
    {
        var books = await BooksAsync();

        Assert.Equal(new Overdrawn(books.Wallet, Usd), await AppendAsync(books, "spend", Day, Spend(books, 10, Usd)));
        await DepositAsync(books, "deposit", 10);

        Assert.IsType<Appended>(await AppendAsync(books, "spend", Day, Spend(books, 10, Usd)));
    }

    [Fact]
    public async Task Deposit_DoesNotWaitForTheAccountLock()
    {
        var books = await BooksAsync();
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await HoldAccountLockAsync(raw, transaction, books, books.Wallet);

        var result = await AppendAsync(books, "deposit", Day, [Line(books.Wallet, 5, Usd, Side.Credit), Line(books.Clearing, 5, Usd, Side.Debit)], limits: Quick);

        Assert.IsType<Appended>(result);
    }

    [Fact]
    public async Task Spend_WhileAnotherSpendHoldsTheAccount_WaitsForIt_AndThenSeesItsLines()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);
        var application = $"spend-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await HoldAccountLockAsync(raw, transaction, books, books.Wallet, shared: true);
        await InsertRawSpendAsync(raw, transaction, books, "first", 100);
        await using var context = Context(books, application);

        var second = EntryStores.Create(context, new FixedTimeProvider(Now), append: Patient)
            .AppendAsync(books.Ledger, new ExternalId("second"), Day, Spend(books, 60, Usd), Cancel);
        await database.WaitUntilWaitingForALockAsync(application, second);
        Assert.False(second.IsCompleted);
        await transaction.CommitAsync(Cancel);

        Assert.Equal(new Overdrawn(books.Wallet, Usd), await second);
        Assert.Equal("2", await EntryCountAsync(books));
    }

    [Fact]
    public async Task Spend_ThatWaitsForTheAccountPastTheLockTimeout_IsBusyAndStoresNothing()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await HoldAccountLockAsync(raw, transaction, books, books.Wallet);
        var logger = new CapturingLogger();

        var result = await AppendAsync(books, "spend", Day, Spend(books, 10, Usd), logger, Quick);

        Assert.Equal(new Busy(), result);
        Assert.Equal([24], logger.EventIds);
        Assert.Equal("1", await EntryCountAsync(books));
    }

    [Fact]
    public async Task Sale_ThatWaitsForAHoldingPastTheLockTimeout_IsBusy()
    {
        var books = await BooksAsync();
        await AppendAsync(books, "buy", Day, [Line(books.Holding, 50, Usd, Side.Debit), Line(books.Clearing, 50, Usd, Side.Credit)]);
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await HoldAccountLockAsync(raw, transaction, books, books.Holding);

        var result = await AppendAsync(books, "sell", Day, [Line(books.Holding, 10, Usd, Side.Credit), Line(books.Clearing, 10, Usd, Side.Debit)], limits: Quick);

        Assert.Equal(new Busy(), result);
    }

    [Fact]
    public async Task TwoEntriesThatLowerTheSameTwoAccounts_InOppositeLineOrder_BothComplete()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);
        await AppendAsync(books, "buy", Day, [Line(books.Holding, 100, Usd, Side.Debit), Line(books.Clearing, 100, Usd, Side.Credit)]);
        var forward = $"forward-{Guid.NewGuid()}";
        var backward = $"backward-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await HoldAccountLockAsync(raw, transaction, books, books.Wallet);
        await using var forwardContext = Context(books, forward);
        await using var backwardContext = Context(books, backward);

        var forwardAppend = EntryStores.Create(forwardContext, new FixedTimeProvider(Now), append: Patient).AppendAsync(
            books.Ledger, new ExternalId("forward"), Day, [Line(books.Wallet, 10, Usd, Side.Debit), Line(books.Holding, 10, Usd, Side.Credit)], Cancel);
        await database.WaitUntilWaitingForALockAsync(forward, forwardAppend);
        var backwardAppend = EntryStores.Create(backwardContext, new FixedTimeProvider(Now), append: Patient).AppendAsync(
            books.Ledger, new ExternalId("backward"), Day, [Line(books.Holding, 10, Usd, Side.Credit), Line(books.Wallet, 10, Usd, Side.Debit)], Cancel);
        await database.WaitUntilWaitingForALockAsync(backward, backwardAppend);
        await transaction.CommitAsync(Cancel);

        Assert.IsType<Appended>(await forwardAppend);
        Assert.IsType<Appended>(await backwardAppend);
    }

    [Fact]
    public async Task AnEntryThatLowersALimitedAccount_InARepeatableReadTransaction_IsRefusedAtCommit()
    {
        var books = await BooksAsync();
        await DepositAsync(books, "deposit", 100);
        await using var raw = await database.OpenAsync(TestCluster.MigratorRole);
        await using var transaction = await raw.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, Cancel);
        await using (var disable = new NpgsqlCommand("ALTER TABLE entries DISABLE TRIGGER entry_period_is_open", raw, transaction))
        {
            await disable.ExecuteNonQueryAsync(Cancel);
        }

        await InsertRawSpendAsync(raw, transaction, books, "spend", 10);

        var error = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync(Cancel));
        Assert.Equal("balance_rule_needs_read_committed", error.ConstraintName);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static EntryLine Line(AccountId account, Int128 amount, CurrencyCode currency, Side side) =>
        new(account, new Money(amount, currency), side);

    private static EntryLine[] Spend(Books books, Int128 amount, CurrencyCode currency) =>
        [Line(books.Wallet, amount, currency, Side.Debit), Line(books.Clearing, amount, currency, Side.Credit)];

    private Task<AppendResult> DepositAsync(Books books, string key, Int128 amount) =>
        AppendAsync(books, key, Day, [Line(books.Wallet, amount, Usd, Side.Credit), Line(books.Clearing, amount, Usd, Side.Debit)]);

    private async Task<AppendResult> AppendAsync(Books books, string key, DateOnly posted, EntryLine[] lines, CapturingLogger? logger = null, AppendSettings? limits = null)
    {
        await using var context = Context(books);
        return await EntryStores.Create(context, new FixedTimeProvider(Now), append: limits, logger: logger)
            .AppendAsync(books.Ledger, new ExternalId(key), posted, lines, Cancel);
    }

    private async Task<BalanceResult> BalanceAsync(Books books, AccountId account, DateOnly asOf)
    {
        await using var context = Context(books);
        return await new BalanceStore(context, new AppendSettings(), Microsoft.Extensions.Logging.Abstractions.NullLogger<BalanceStore>.Instance)
            .BalanceAsync(books.Ledger, account, asOf, Cancel);
    }

    private LedgerDbContext Context(Books books, string? application = null)
    {
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString(TestCluster.ServerRole));
        if (application is not null)
        {
            connection.ApplicationName = application;
        }

        return new LedgerDbContext(LedgerDbContext.CreateOptions(connection.ConnectionString), books.Tenant);
    }

    private async Task<Books> BooksAsync()
    {
        string[] limited = [.. new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() }.Order(StringComparer.Ordinal)];
        var books = new Books(
            new TenantId(Guid.NewGuid()),
            new LedgerId(Guid.NewGuid()),
            new AccountId(Guid.Parse(limited[0])),
            new AccountId(Guid.Parse(limited[1])),
            new AccountId(Guid.NewGuid()),
            new AccountId(Guid.NewGuid()));
        await InsertBooksAsync(books);
        return books;
    }

    private Task<long> InsertBooksAsync(Books books) =>
        database.ExecuteAsync(
            """
            INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES (@tenant, @ledger, gen_random_uuid()::text, now(), 'seed');
            INSERT INTO accounts (tenant_id, ledger_id, id, external_id, balance_rule, created_at, created_by) VALUES
                (@tenant, @ledger, @wallet, 'wallet', 2, now(), 'seed'),
                (@tenant, @ledger, @holding, 'holding', 3, now(), 'seed'),
                (@tenant, @ledger, @clearing, 'clearing', 1, now(), 'seed'),
                (@tenant, @ledger, @other, 'other', 1, now(), 'seed');
            """,
            TestCluster.MigratorRole,
            books.Tenant,
            ("tenant", books.Tenant.Value),
            ("ledger", books.Ledger.Value),
            ("wallet", books.Wallet.Value),
            ("holding", books.Holding.Value),
            ("clearing", books.Clearing.Value),
            ("other", books.Other.Value));

    private async Task<string> EntryCountAsync(Books books) =>
        (string)(await database.QueryAsync($"SELECT count(*)::text FROM entries WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}'"))[0][0]!;

    private static async Task HoldAccountLockAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Books books, AccountId account, bool shared = false)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT pg_advisory_xact_lock{(shared ? "_shared" : "")}(hashtextextended('magntre.account-balance:' || @tenant::text || ':' || @ledger::text || ':' || @account::text, 0))",
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", books.Tenant.Value);
        command.Parameters.AddWithValue("ledger", books.Ledger.Value);
        command.Parameters.AddWithValue("account", account.Value);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task InsertRawSpendAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Books books, string key, int amount)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant::text, true);
            INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by)
            VALUES (@tenant, @ledger, @id, @key, '2026-12-10', now(), 'seed');
            INSERT INTO lines (tenant_id, ledger_id, entry_id, position, account_id, amount, currency, side)
            VALUES (@tenant, @ledger, @id, 0, @wallet, @amount, 'USD', 1), (@tenant, @ledger, @id, 1, @clearing, @amount, 'USD', 2);
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", books.Tenant.Value);
        command.Parameters.AddWithValue("ledger", books.Ledger.Value);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("wallet", books.Wallet.Value);
        command.Parameters.AddWithValue("clearing", books.Clearing.Value);
        command.Parameters.AddWithValue("amount", (long)amount);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private sealed record Books(TenantId Tenant, LedgerId Ledger, AccountId Wallet, AccountId Holding, AccountId Clearing, AccountId Other);
}
