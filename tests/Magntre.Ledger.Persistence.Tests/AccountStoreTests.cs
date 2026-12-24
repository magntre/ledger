using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public class AccountStoreTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private static readonly DateTimeOffset First = new(2026, 12, 19, 9, 30, 0, 123, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = First.AddHours(5);
    private static readonly DateOnly Posted = new(2026, 12, 18);
    private static readonly AppendSettings Patient = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));

    [Fact]
    public async Task Repeat_OfTheSameKey_ReturnsTheStoredAccountAndChangesNothing()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();
        await using var context = Context(books);
        var created = Assert.IsType<AccountCreated>(await Store(context, First).CreateAsync(books.Ledger, new ExternalId("cash"), BalanceRule.None, Cancel));

        var repeat = await Store(context, Later, logger).CreateAsync(books.Ledger, new ExternalId("cash"), BalanceRule.None, Cancel);

        Assert.Equal(4, created.Id.Value.Version);
        Assert.Equal(new AccountReplayed(created.Id), repeat);
        Assert.Equal([31], logger.EventIds);
        var message = Assert.Single(logger.Messages);
        Assert.Contains(created.Id.Value.ToString(), message);
        Assert.DoesNotContain("cash", message);
        Assert.Equal(["1"], await StoredAsync(books));
        Assert.Equal(First, await CreatedAtAsync(books));
    }

    [Fact]
    public async Task Create_StoresTheBalanceRuleItWasGiven()
    {
        var books = await BooksAsync();
        await using var context = Context(books);
        var store = Store(context, First);

        foreach (var rule in Enum.GetValues<BalanceRule>())
        {
            Assert.IsType<AccountCreated>(await store.CreateAsync(books.Ledger, new ExternalId($"rule-{rule}"), rule, Cancel));
        }

        Assert.Equal(
            ["rule-CreditsCoverDebits:2", "rule-DebitsCoverCredits:3", "rule-None:1"],
            await RulesAsync(books));
    }

    [Fact]
    public async Task Repeat_OfTheSameKeyWithAnotherBalanceRule_IsAConflictWithTheStoredAccountAndChangesNothing()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();
        await using var context = Context(books);
        var created = Assert.IsType<AccountCreated>(
            await Store(context, First).CreateAsync(books.Ledger, new ExternalId("wallet"), BalanceRule.CreditsCoverDebits, Cancel));

        var repeat = await Store(context, Later, logger).CreateAsync(books.Ledger, new ExternalId("wallet"), BalanceRule.None, Cancel);

        Assert.Equal(new AccountConflict(created.Id), repeat);
        Assert.Equal([35], logger.EventIds);
        var message = Assert.Single(logger.Messages);
        Assert.Contains(created.Id.Value.ToString(), message);
        Assert.DoesNotContain("wallet", message);
        Assert.Equal(["wallet:2"], await RulesAsync(books));
        Assert.Equal(First, await CreatedAtAsync(books));
    }

    [Fact]
    public async Task SameKey_InAnotherLedgerOfTheTenant_IsANewAccount()
    {
        var books = await BooksAsync();
        var other = await BooksAsync(books.Tenant);
        await using var context = Context(books);
        var store = Store(context, First);
        var created = Assert.IsType<AccountCreated>(await store.CreateAsync(books.Ledger, new ExternalId("cash"), BalanceRule.None, Cancel));

        var elsewhere = await store.CreateAsync(other.Ledger, new ExternalId("cash"), BalanceRule.None, Cancel);

        Assert.NotEqual(created.Id, Assert.IsType<AccountCreated>(elsewhere).Id);
        Assert.Equal(["1"], await StoredAsync(books));
        Assert.Equal(["1"], await StoredAsync(other));
    }

    [Fact]
    public async Task SameKeyInTheSameLedgerId_OfTwoTenants_IsTwoAccounts()
    {
        var ledger = new LedgerId(Guid.NewGuid());
        var mine = await BooksAsync(ledger: ledger);
        var theirs = await BooksAsync(ledger: ledger);
        await using var mineContext = Context(mine);
        await using var theirsContext = Context(theirs);

        var first = await Store(mineContext, First).CreateAsync(ledger, new ExternalId("cash"), BalanceRule.None, Cancel);
        var second = await Store(theirsContext, Later).CreateAsync(ledger, new ExternalId("cash"), BalanceRule.None, Cancel);

        Assert.NotEqual(Assert.IsType<AccountCreated>(first).Id, Assert.IsType<AccountCreated>(second).Id);
        Assert.Equal(["1"], await StoredAsync(mine));
        Assert.Equal(["1"], await StoredAsync(theirs));
    }

    [Fact]
    public async Task Create_InALedgerTheTenantDoesNotHave_IsNoSuchLedgerAndStoresNothing()
    {
        var books = await BooksAsync();
        var foreign = await BooksAsync();
        var logger = new CapturingLogger();
        await using var context = Context(books);
        var store = Store(context, First, logger);

        var unknown = await store.CreateAsync(new LedgerId(Guid.NewGuid()), new ExternalId("cash"), BalanceRule.None, Cancel);
        var ofAnotherTenant = await store.CreateAsync(foreign.Ledger, new ExternalId("cash"), BalanceRule.None, Cancel);

        Assert.Equal(new NoSuchLedger(), unknown);
        Assert.Equal(new NoSuchLedger(), ofAnotherTenant);
        Assert.Equal([34, 34], logger.EventIds);
        Assert.Equal(["0"], await StoredAsync(books));
        Assert.Equal(["0"], await StoredAsync(foreign));
    }

    [Fact]
    public async Task Race_WhenTheOtherCreateCommits_IsAnsweredAsARepeatOfIt()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();

        var (result, rawId) = await RaceAsync(books, commit: true, logger);

        Assert.Equal(new AccountReplayed(new AccountId(rawId)), result);
        Assert.Equal([32, 31], logger.EventIds);
        Assert.Equal(["1"], await StoredAsync(books));
    }

    [Fact]
    public async Task Race_WhenTheOtherCreateCommitsAnotherBalanceRule_IsAConflictWithIt()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();

        var (result, rawId) = await RaceAsync(books, commit: true, logger, BalanceRule.CreditsCoverDebits);

        Assert.Equal(new AccountConflict(new AccountId(rawId)), result);
        Assert.Equal([32, 35], logger.EventIds);
        Assert.Equal(["RACE:2"], await RulesAsync(books));
    }

    [Fact]
    public async Task Race_WhenTheOtherCreateRollsBack_CreatesTheAccount()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();

        var (result, rawId) = await RaceAsync(books, commit: false, logger, rule: BalanceRule.DebitsCoverCredits);

        var created = Assert.IsType<AccountCreated>(result);
        Assert.NotEqual(rawId, created.Id.Value);
        Assert.Empty(logger.EventIds);
        Assert.Equal(["RACE:3"], await RulesAsync(books));
    }

    [Fact]
    public async Task Create_WhileAnotherTransactionHoldsTheKey_IsBusyOnceTheLockTimeoutPasses()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawAccountAsync(raw, transaction, books, Guid.NewGuid());
        await using var context = Context(books);
        var quick = new AppendSettings(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

        var result = await Store(context, First, logger, quick).CreateAsync(books.Ledger, new ExternalId("RACE"), BalanceRule.None, Cancel);

        Assert.Equal(new AccountBusy(), result);
        Assert.Equal([33], logger.EventIds);
        await transaction.RollbackAsync(Cancel);
        Assert.Equal(["0"], await StoredAsync(books));
    }

    [Fact]
    public async Task AnEntry_CanBeAppendedToAccountsCreatedThroughTheStore()
    {
        var books = await BooksAsync();
        await using var context = Context(books);
        var store = Store(context, First);
        var debited = Assert.IsType<AccountCreated>(await store.CreateAsync(books.Ledger, new ExternalId("debited"), BalanceRule.None, Cancel)).Id;
        var credited = Assert.IsType<AccountCreated>(await store.CreateAsync(books.Ledger, new ExternalId("credited"), BalanceRule.None, Cancel)).Id;
        var usd = CurrencyCode.Parse("USD");
        EntryLine[] lines =
        [
            new EntryLine(debited, new Money(5, usd), Side.Debit),
            new EntryLine(credited, new Money(5, usd), Side.Credit),
        ];

        var result = await EntryStores.Create(context, TimeProvider.System)
            .AppendAsync(books.Ledger, new ExternalId("INV-1"), Posted, lines, Cancel);

        Assert.IsType<Appended>(result);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private LedgerDbContext Context(Books books) => database.Context(TestCluster.ServerRole, books.Tenant);

    private static AccountStore Store(
        LedgerDbContext context,
        DateTimeOffset now,
        CapturingLogger? logger = null,
        AppendSettings? limits = null) =>
        new(context, Callers.Plugin, new FixedTimeProvider(now), limits ?? new AppendSettings(), (ILogger<AccountStore>?)logger ?? NullLogger<AccountStore>.Instance);

    private async Task<Books> BooksAsync(TenantId? tenant = null, LedgerId? ledger = null)
    {
        var books = new Books(tenant ?? new TenantId(Guid.NewGuid()), ledger ?? new LedgerId(Guid.NewGuid()));
        await database.ExecuteAsync(
            "INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES (@tenant, @ledger, gen_random_uuid()::text, now(), 'seed')",
            TestCluster.MigratorRole,
            books.Tenant,
            ("tenant", books.Tenant.Value),
            ("ledger", books.Ledger.Value));
        return books;
    }

    private async Task<List<string>> StoredAsync(Books books) =>
        (await database.QueryAsync(
            $"SELECT count(*)::text FROM accounts WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}'"))
        .Select(row => (string)row[0]!)
        .ToList();

    private async Task<List<string>> RulesAsync(Books books) =>
        (await database.QueryAsync(
            $"SELECT external_id || ':' || balance_rule FROM accounts WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}' ORDER BY external_id COLLATE \"C\""))
        .Select(row => (string)row[0]!)
        .ToList();

    private async Task<DateTimeOffset> CreatedAtAsync(Books books) =>
        new(((DateTime)(await database.QueryAsync(
            $"SELECT created_at FROM accounts WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}'"))
            .Single()[0]!).ToUniversalTime());

    private async Task<(CreateAccountResult Result, Guid RawId)> RaceAsync(Books books, bool commit, CapturingLogger logger, BalanceRule rawRule = BalanceRule.None, BalanceRule rule = BalanceRule.None)
    {
        var rawId = Guid.NewGuid();
        var application = $"race-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawAccountAsync(raw, transaction, books, rawId, rawRule);
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString(TestCluster.ServerRole)) { ApplicationName = application };
        await using var context = new LedgerDbContext(LedgerDbContext.CreateOptions(connection.ConnectionString), books.Tenant);

        var create = Store(context, First, logger, Patient).CreateAsync(books.Ledger, new ExternalId("RACE"), rule, Cancel);
        await database.WaitUntilWaitingForALockAsync(application, create);
        if (commit)
        {
            await transaction.CommitAsync(Cancel);
        }
        else
        {
            await transaction.RollbackAsync(Cancel);
        }

        return (await create, rawId);
    }

    private static async Task InsertRawAccountAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Books books, Guid id, BalanceRule rule = BalanceRule.None)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant::text, true);
            INSERT INTO accounts (tenant_id, ledger_id, id, external_id, balance_rule, created_at, created_by)
            VALUES (@tenant, @ledger, @id, 'RACE', @rule, now(), 'seed');
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", books.Tenant.Value);
        command.Parameters.AddWithValue("ledger", books.Ledger.Value);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("rule", (short)rule);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private sealed record Books(TenantId Tenant, LedgerId Ledger);
}
