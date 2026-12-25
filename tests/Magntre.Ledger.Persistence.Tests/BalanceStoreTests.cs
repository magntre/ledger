using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public class BalanceStoreTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly CurrencyCode Usd = CurrencyCode.Parse("USD");
    private static readonly CurrencyCode Tokn = CurrencyCode.Parse("TOKN.NET1");

    [Fact]
    public async Task Balance_SumsDebitsAndCreditsPerCurrency_OrderedByCurrency()
    {
        var books = await BooksAsync();
        await AppendAsync(books, "A", Day(10), (books.Cash, Usd, 100, Side.Debit), (books.Sales, Usd, 100, Side.Credit));
        await AppendAsync(books, "B", Day(11), (books.Cash, Usd, 30, Side.Credit), (books.Sales, Usd, 30, Side.Debit));
        await AppendAsync(books, "C", Day(12), (books.Cash, Tokn, 7, Side.Debit), (books.Sales, Tokn, 7, Side.Credit));
        await AppendAsync(books, "D", Day(12), (books.Cash, Usd, 5, Side.Debit), (books.Sales, Usd, 5, Side.Credit));
        var logger = new CapturingLogger();

        var result = await BalanceAsync(books, books.Cash, Day(20), logger);

        var balance = Assert.IsType<BalanceRead>(result).Balance;
        Assert.Equal([new CurrencyBalance(Tokn, 7, 0), new CurrencyBalance(Usd, 105, 30)], balance.Currencies);
        Assert.Equal(75, balance.Currencies[1].Net);
        Assert.Equal(Day(20), balance.AsOf);
        Assert.Null(balance.LockedThrough);
        Assert.Empty(logger.EventIds);
    }

    [Fact]
    public async Task Balance_IncludesEveryLineOnOrBeforeTheDate_AndNoneAfter()
    {
        var books = await BooksAsync();
        await AppendAsync(books, "A", Day(10), (books.Cash, Usd, 100, Side.Debit), (books.Sales, Usd, 100, Side.Credit));
        await AppendAsync(books, "B", Day(11), (books.Cash, Usd, 30, Side.Credit), (books.Sales, Usd, 30, Side.Debit));
        await AppendAsync(books, "D", Day(12), (books.Cash, Usd, 5, Side.Debit), (books.Sales, Usd, 5, Side.Credit));

        Assert.Empty(await CurrenciesAsync(books, Day(9)));
        Assert.Equal([new CurrencyBalance(Usd, 100, 0)], await CurrenciesAsync(books, Day(10)));
        Assert.Equal([new CurrencyBalance(Usd, 100, 30)], await CurrenciesAsync(books, Day(11)));
        Assert.Equal([new CurrencyBalance(Usd, 105, 30)], await CurrenciesAsync(books, Day(12)));
    }

    [Fact]
    public async Task Balance_OfAnAccountWithNoLines_IsEmptyAndNotAMissingAccount()
    {
        var books = await BooksAsync();

        var balance = Assert.IsType<BalanceRead>(await BalanceAsync(books, books.Cash, Day(20))).Balance;

        Assert.Empty(balance.Currencies);
    }

    [Fact]
    public async Task Balance_CountsOnlyTheAskedAccountOfTheAskedLedgerOfTheAskedTenant_WhateverTheOthersAreCalled()
    {
        var books = await BooksAsync();
        var sameAccountInAnotherLedger = await BooksAsync(books.Tenant, books.Cash);
        var sameIdsInAnotherTenant = await BooksAsync(null, books.Cash, books.Ledger);
        await AppendAsync(books, "A", Day(10), (books.Cash, Usd, 100, Side.Debit), (books.Sales, Usd, 100, Side.Credit));
        await AppendAsync(sameAccountInAnotherLedger, "A", Day(10), (sameAccountInAnotherLedger.Cash, Usd, 9, Side.Debit), (sameAccountInAnotherLedger.Sales, Usd, 9, Side.Credit));
        await AppendAsync(sameIdsInAnotherTenant, "A", Day(10), (sameIdsInAnotherTenant.Cash, Usd, 4, Side.Debit), (sameIdsInAnotherTenant.Sales, Usd, 4, Side.Credit));

        Assert.Equal([new CurrencyBalance(Usd, 100, 0)], await CurrenciesAsync(books, Day(20)));
        Assert.Equal([new CurrencyBalance(Usd, 0, 100)], await CurrenciesAsync(books, Day(20), books.Sales));
        Assert.Equal([new CurrencyBalance(Usd, 9, 0)], await CurrenciesAsync(sameAccountInAnotherLedger, Day(20)));
        Assert.Equal([new CurrencyBalance(Usd, 4, 0)], await CurrenciesAsync(sameIdsInAnotherTenant, Day(20)));
    }

    [Fact]
    public async Task Balance_CarriesTheLockedThroughDate_SoACallerKnowsWhetherTheDateIsFinal()
    {
        var books = await BooksAsync();
        foreach (var through in new[] { "2026-12-10", "2026-12-15" })
        {
            await database.ExecuteAsync(
                $"INSERT INTO ledger_locks (tenant_id, ledger_id, through_date, created_at, created_by) VALUES (@tenant, @ledger, '{through}', now(), 'seed')",
                TestCluster.ServerRole,
                books.Tenant,
                ("tenant", books.Tenant.Value),
                ("ledger", books.Ledger.Value));
        }

        var final = Assert.IsType<BalanceRead>(await BalanceAsync(books, books.Cash, Day(15))).Balance;
        var open = Assert.IsType<BalanceRead>(await BalanceAsync(books, books.Cash, Day(16))).Balance;

        Assert.Equal(Day(15), final.LockedThrough);
        Assert.True(final.IsFinal);
        Assert.Equal(Day(15), open.LockedThrough);
        Assert.False(open.IsFinal);
        var store = new BalanceStore(Context(books), new AppendSettings(), new CapturingLogger());
        Assert.True(Assert.IsType<TrialBalanceRead>(await store.TrialBalanceAsync(books.Ledger, Day(15), 1, Cancel)).Balance.IsFinal);
        Assert.False(Assert.IsType<TrialBalanceRead>(await store.TrialBalanceAsync(books.Ledger, Day(16), 1, Cancel)).Balance.IsFinal);
    }

    [Fact]
    public async Task Balance_OfAnAccountTheLedgerDoesNotHave_IsNoSuchAccount()
    {
        var books = await BooksAsync();
        var other = await BooksAsync(books.Tenant);
        var logger = new CapturingLogger();
        var noLedger = books with { Ledger = new LedgerId(Guid.NewGuid()) };

        Assert.Equal(new BalanceNoSuchLedger(), await BalanceAsync(noLedger, books.Cash, Day(20), logger));
        Assert.Equal(new BalanceNoSuchAccount(), await BalanceAsync(books, Guid.NewGuid(), Day(20), logger));
        Assert.Equal(new BalanceNoSuchAccount(), await BalanceAsync(books, other.Cash, Day(20), logger));
        Assert.Equal([64, 61, 61], logger.EventIds);
    }

    [Fact]
    public async Task Balance_OfAnAccountThatBelongsToAnotherTenant_IsNoSuchAccountAndShowsNoAmounts()
    {
        var books = await BooksAsync();
        await AppendAsync(books, "A", Day(10), (books.Cash, Usd, 100, Side.Debit), (books.Sales, Usd, 100, Side.Credit));
        var stranger = books with { Tenant = new TenantId(Guid.NewGuid()) };

        Assert.Equal(new BalanceNoSuchLedger(), await BalanceAsync(stranger, books.Cash, Day(20)));
    }

    [Fact]
    public async Task Balance_WhoseTotalIsExactlyTheLargestAmount_IsReturned_AndTheEntryRepeats()
    {
        var books = await BooksAsync();
        (Guid, CurrencyCode, Int128, Side)[] lines = [(books.Cash, Usd, Int128.MaxValue, Side.Debit), (books.Sales, Usd, Int128.MaxValue, Side.Credit)];
        await AppendAsync(books, "A", Day(10), lines);

        var balance = Assert.IsType<BalanceRead>(await BalanceAsync(books, books.Cash, Day(20))).Balance;

        Assert.Equal([new CurrencyBalance(Usd, Int128.MaxValue, 0)], balance.Currencies);
        Assert.IsType<Replayed>(await TryAppendAsync(books, "A", Day(10), lines));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Balance_WhoseTotalDoesNotFitIn128Bits_IsNamedAndNotWrapped(bool onTheDebitSide)
    {
        var books = await BooksAsync();
        var half = (Int128.MaxValue / 2) + 1;
        var (cash, sales) = onTheDebitSide ? (Side.Debit, Side.Credit) : (Side.Credit, Side.Debit);
        await AppendAsync(books, "A", Day(10), (books.Cash, Usd, half, cash), (books.Sales, Usd, half, sales));
        await AppendAsync(books, "B", Day(11), (books.Cash, Usd, half, cash), (books.Sales, Usd, half, sales));
        var logger = new CapturingLogger();

        var result = await BalanceAsync(books, books.Cash, Day(20), logger);

        Assert.Equal(new BalanceTotalTooLarge(Usd), result);
        Assert.Equal([62], logger.EventIds);
        var trial = await new BalanceStore(Context(books), new AppendSettings(), logger).TrialBalanceAsync(books.Ledger, Day(20), 2, Cancel);
        Assert.Equal(Usd, Assert.IsType<TrialBalanceTotalTooLarge>(trial).Currency);
        Assert.Equal([62, 67], logger.EventIds);
        Assert.Equal([new CurrencyBalance(Usd, onTheDebitSide ? half : 0, onTheDebitSide ? 0 : half)], Assert.IsType<BalanceRead>(await BalanceAsync(books, books.Cash, Day(10))).Balance.Currencies);
    }

    [Fact]
    public async Task Balance_ThatWaitsPastTheLockTimeoutForATableLock_IsBusy()
    {
        var books = await BooksAsync();
        await using var raw = await database.OpenAsync(TestCluster.MigratorRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await using (var hold = new NpgsqlCommand("LOCK TABLE lines IN ACCESS EXCLUSIVE MODE", raw, transaction))
        {
            await hold.ExecuteNonQueryAsync(Cancel);
        }

        var quick = new AppendSettings(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        var logger = new CapturingLogger();

        var result = await new BalanceStore(Context(books), quick, logger).BalanceAsync(books.Ledger, new AccountId(books.Cash), Day(20), Cancel);

        Assert.Equal(new BalanceBusy(), result);
        Assert.Equal([63], logger.EventIds);
    }

    [Fact]
    public async Task Balance_CancelledByTheCallerWhileItWaits_IsCancelledAndNotBusy()
    {
        var books = await BooksAsync();
        var application = $"balance-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.MigratorRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await using (var hold = new NpgsqlCommand("LOCK TABLE lines IN ACCESS EXCLUSIVE MODE", raw, transaction))
        {
            await hold.ExecuteNonQueryAsync(Cancel);
        }

        var patient = new AppendSettings(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString(TestCluster.ServerRole)) { ApplicationName = application };
        await using var context = new LedgerDbContext(LedgerDbContext.CreateOptions(connection.ConnectionString), books.Tenant);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var logger = new CapturingLogger();

        var reading = new BalanceStore(context, patient, logger).BalanceAsync(books.Ledger, new AccountId(books.Cash), Day(20), cancel.Token);
        await database.WaitUntilWaitingForALockAsync(application, reading);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        Assert.Empty(logger.EventIds);
    }

    [Fact]
    public async Task TrialBalance_HasARowForEachAccountAndCurrencyOfTheLedgerOfTheTenant_UpToTheDateAndTheRowLimit()
    {
        var books = await BooksAsync();
        var elsewhere = await BooksAsync(null, books.Cash, books.Ledger);
        await AppendAsync(books, "A", Day(10), (books.Cash, Usd, 100, Side.Debit), (books.Sales, Usd, 100, Side.Credit));
        await AppendAsync(books, "B", Day(11), (books.Cash, Tokn, 7, Side.Debit), (books.Sales, Tokn, 7, Side.Credit));
        await AppendAsync(books, "C", Day(12), (books.Cash, Usd, 5, Side.Debit), (books.Sales, Usd, 5, Side.Credit));
        await AppendAsync(elsewhere, "A", Day(10), (elsewhere.Cash, Usd, 4, Side.Debit), (elsewhere.Sales, Usd, 4, Side.Credit));
        var store = new BalanceStore(Context(books), new AppendSettings(), new CapturingLogger());
        var stranger = books with { Tenant = new TenantId(Guid.NewGuid()) };

        var balance = Assert.IsType<TrialBalanceRead>(await store.TrialBalanceAsync(books.Ledger, Day(11), 4, Cancel)).Balance;

        Assert.Equal(4, balance.Rows.Count);
        Assert.Equal(balance.Rows.OrderBy(row => row.ExternalId.Value, StringComparer.Ordinal).ThenBy(row => row.Balance.Currency.Value, StringComparer.Ordinal), balance.Rows);
        Assert.Equal(
            [new CurrencyBalance(Tokn, 7, 0), new CurrencyBalance(Usd, 100, 0)],
            balance.Rows.Where(row => row.Account.Value == books.Cash).Select(row => row.Balance));
        Assert.Equal(new TrialBalanceTooManyRows(3), await store.TrialBalanceAsync(books.Ledger, Day(11), 3, Cancel));
        Assert.Equal(
            new TrialBalanceNoSuchLedger(),
            await new BalanceStore(Context(stranger), new AppendSettings(), new CapturingLogger()).TrialBalanceAsync(books.Ledger, Day(11), 4, Cancel));
    }

    [Fact]
    public async Task AccountLines_AreWalkedInDateOrderPageByPage_ForTheLedgerOfTheTenant()
    {
        var books = await BooksAsync();
        var elsewhere = await BooksAsync(null, books.Cash, books.Ledger);
        await AppendAsync(books, "late", Day(12), (books.Cash, Usd, 3, Side.Debit), (books.Sales, Usd, 3, Side.Credit));
        await AppendAsync(books, "early", Day(10), (books.Cash, Usd, 1, Side.Debit), (books.Cash, Tokn, 2, Side.Debit), (books.Sales, Usd, 1, Side.Credit), (books.Sales, Tokn, 2, Side.Credit));
        await AppendAsync(books, "later", Day(12), (books.Cash, Usd, 5, Side.Debit), (books.Sales, Usd, 5, Side.Credit));
        await AppendAsync(books, "after", Day(13), (books.Cash, Usd, 9, Side.Debit), (books.Sales, Usd, 9, Side.Credit));
        await AppendAsync(books, "before", Day(9), (books.Cash, Usd, 8, Side.Debit), (books.Sales, Usd, 8, Side.Credit));
        await database.ExecuteAsync(
            "INSERT INTO ledger_locks (tenant_id, ledger_id, through_date, created_at, created_by) VALUES (@tenant, @ledger, '2026-12-11', now(), 'seed')",
            TestCluster.ServerRole,
            books.Tenant,
            ("tenant", books.Tenant.Value),
            ("ledger", books.Ledger.Value));
        await AppendAsync(elsewhere, "early", Day(11), (elsewhere.Cash, Usd, 4, Side.Debit), (elsewhere.Sales, Usd, 4, Side.Credit));
        var store = new LineStore(Context(books), new AppendSettings(), new CapturingLogger());
        var cash = new AccountId(books.Cash);
        var walked = new List<AccountLine>();
        LinePosition? after = null;

        do
        {
            var page = Assert.IsType<AccountLinesRead>(await store.AccountLinesAsync(books.Ledger, cash, Day(10), Day(12), after, 1, Cancel)).Page;
            walked.Add(Assert.Single(page.Lines));
            Assert.Equal(Day(11), page.LockedThrough);
            after = page.Next;
        }
        while (after is not null && walked.Count < 9);

        Assert.Equal(
            [("early", (Int128)1, Usd), ("early", 2, Tokn), ("late", 3, Usd), ("later", 5, Usd)],
            walked.Select(line => (line.EntryExternalId.Value, line.Amount, line.Currency)).OrderBy(line => line.Item2));
        Assert.Equal(walked.OrderBy(line => line.PostingDate).ThenBy(line => line.Entry.ToString(), StringComparer.Ordinal), walked);
        Assert.Equal(
            new AccountLinesNoSuchAccount(),
            await store.AccountLinesAsync(books.Ledger, new AccountId(Guid.NewGuid()), Day(10), Day(12), null, 1, Cancel));
        var stranger = new LineStore(Context(books with { Tenant = new TenantId(Guid.NewGuid()) }), new AppendSettings(), new CapturingLogger());
        Assert.Equal(
            new AccountLinesNoSuchLedger(),
            await stranger.AccountLinesAsync(books.Ledger, cash, Day(10), Day(12), null, 1, Cancel));
    }

    [Fact]
    public async Task Accounts_AreWalkedInKeyOrderPageByPage_ForTheLedgerOfTheTenant()
    {
        var books = await BooksAsync(cash: Guid.Parse("ffffffff-ffff-4fff-bfff-ffffffffffff"));
        await BooksAsync(null, books.Cash, books.Ledger);
        var store = new AccountListStore(Context(books), new AppendSettings(), new CapturingLogger());
        var walked = new List<ListedAccount>();
        ExternalId? after = null;

        do
        {
            var page = Assert.IsType<AccountListRead>(await store.ListAsync(books.Ledger, after, 1, Cancel)).Page;
            walked.Add(Assert.Single(page.Accounts));
            after = page.Next;
        }
        while (after is not null && walked.Count < 9);

        Assert.Equal([(books.Cash, "cash"), (books.Sales, "sales")], walked.Select(account => (account.Id, account.ExternalId.Value)));
        var past = Assert.IsType<AccountListRead>(await store.ListAsync(books.Ledger, new ExternalId("sales"), 1, Cancel)).Page;
        Assert.Empty(past.Accounts);
        Assert.Null(past.Next);
        var stranger = new AccountListStore(Context(books with { Tenant = new TenantId(Guid.NewGuid()) }), new AppendSettings(), new CapturingLogger());
        Assert.Equal(new AccountListNoSuchLedger(), await stranger.ListAsync(books.Ledger, null, 1, Cancel));
    }

    [Fact]
    public async Task AnEntry_IsReadWithItsLines_ForTheLedgerOfTheTenant()
    {
        var books = await BooksAsync();
        await AppendAsync(books, "invoice-1", Day(3), (books.Cash, Usd, 250, Side.Debit), (books.Sales, Usd, 250, Side.Credit));
        var appended = new EntryId((Guid)(await database.QueryAsync($"SELECT id FROM entries WHERE tenant_id = '{books.Tenant}'"))[0][0]!);
        var store = new EntryReadStore(Context(books), new AppendSettings(), new CapturingLogger());

        var entry = Assert.IsType<EntryFound>(await store.ReadAsync(books.Ledger, appended, Cancel)).Entry;

        Assert.Equal((appended, Day(3)), (entry.Id, entry.PostingDate));
        Assert.Equal(
            [(books.Cash, Side.Debit, (Int128)250), (books.Sales, Side.Credit, 250)],
            entry.Lines.Select(line => (line.Account.Value, line.Side, line.Money.Amount)));
        Assert.Equal(new EntryNoSuchEntry(), await store.ReadAsync(books.Ledger, new EntryId(Guid.CreateVersion7()), Cancel));
        var sibling = await BooksAsync(books.Tenant);
        Assert.Equal(new EntryNoSuchEntry(), await store.ReadAsync(sibling.Ledger, appended, Cancel));
        var stranger = new EntryReadStore(Context(books with { Tenant = new TenantId(Guid.NewGuid()) }), new AppendSettings(), new CapturingLogger());
        Assert.Equal(new EntryNoSuchLedger(), await stranger.ReadAsync(books.Ledger, appended, Cancel));
    }

    private static DateOnly Day(int day) => new(2026, 12, day);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private LedgerDbContext Context(Books books) =>
        new(LedgerDbContext.CreateOptions(database.ConnectionString(TestCluster.ServerRole)), books.Tenant);

    private async Task<IReadOnlyList<CurrencyBalance>> CurrenciesAsync(Books books, DateOnly asOf, Guid? account = null) =>
        Assert.IsType<BalanceRead>(await BalanceAsync(books, account ?? books.Cash, asOf)).Balance.Currencies;

    private async Task<BalanceResult> BalanceAsync(Books books, Guid account, DateOnly asOf, CapturingLogger? logger = null)
    {
        await using var context = Context(books);
        return await new BalanceStore(context, new AppendSettings(), logger ?? new CapturingLogger())
            .BalanceAsync(books.Ledger, new AccountId(account), asOf, Cancel);
    }

    private async Task AppendAsync(Books books, string key, DateOnly posted, params (Guid Account, CurrencyCode Currency, Int128 Amount, Side Side)[] lines) =>
        Assert.IsType<Appended>(await TryAppendAsync(books, key, posted, lines));

    private async Task<AppendResult> TryAppendAsync(Books books, string key, DateOnly posted, (Guid Account, CurrencyCode Currency, Int128 Amount, Side Side)[] lines)
    {
        await using var context = Context(books);
        return await EntryStores.Create(context, new FixedTimeProvider(Now))
            .AppendAsync(
                books.Ledger,
                new ExternalId(key),
                posted,
                [.. lines.Select(line => new EntryLine(new AccountId(line.Account), new Money(line.Amount, line.Currency), line.Side))],
                Cancel);
    }

    private async Task<Books> BooksAsync(TenantId? tenant = null, Guid? cash = null, LedgerId? ledger = null)
    {
        var books = new Books(tenant ?? new TenantId(Guid.NewGuid()), ledger ?? new LedgerId(Guid.NewGuid()), cash ?? Guid.NewGuid(), Guid.NewGuid());
        await database.ExecuteAsync(
            """
            INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES (@tenant, @ledger, gen_random_uuid()::text, now(), 'seed');
            INSERT INTO accounts (tenant_id, ledger_id, id, external_id, balance_rule, created_at, created_by) VALUES (@tenant, @ledger, @cash, 'cash', 1, now(), 'seed'), (@tenant, @ledger, @sales, 'sales', 1, now(), 'seed');
            """,
            TestCluster.MigratorRole,
            books.Tenant,
            ("tenant", books.Tenant.Value),
            ("ledger", books.Ledger.Value),
            ("cash", books.Cash),
            ("sales", books.Sales));
        return books;
    }

    private sealed record Books(TenantId Tenant, LedgerId Ledger, Guid Cash, Guid Sales);
}
