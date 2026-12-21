using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Magntre.Core.Persistence.Tests;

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
        var created = Assert.IsType<AccountCreated>(await Store(context, First).CreateAsync(books.Ledger, new ExternalId("cash"), Cancel));

        var repeat = await Store(context, Later, logger).CreateAsync(books.Ledger, new ExternalId("cash"), Cancel);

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
    public async Task SameKey_InAnotherLedgerOfTheTenant_IsANewAccount()
    {
        var books = await BooksAsync();
        var other = await BooksAsync(books.Tenant);
        await using var context = Context(books);
        var store = Store(context, First);
        var created = Assert.IsType<AccountCreated>(await store.CreateAsync(books.Ledger, new ExternalId("cash"), Cancel));

        var elsewhere = await store.CreateAsync(other.Ledger, new ExternalId("cash"), Cancel);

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

        var first = await Store(mineContext, First).CreateAsync(ledger, new ExternalId("cash"), Cancel);
        var second = await Store(theirsContext, Later).CreateAsync(ledger, new ExternalId("cash"), Cancel);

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

        var unknown = await store.CreateAsync(new LedgerId(Guid.NewGuid()), new ExternalId("cash"), Cancel);
        var ofAnotherTenant = await store.CreateAsync(foreign.Ledger, new ExternalId("cash"), Cancel);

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
    public async Task Race_WhenTheOtherCreateRollsBack_CreatesTheAccount()
    {
        var books = await BooksAsync();
        var logger = new CapturingLogger();

        var (result, rawId) = await RaceAsync(books, commit: false, logger);

        var created = Assert.IsType<AccountCreated>(result);
        Assert.NotEqual(rawId, created.Id.Value);
        Assert.Empty(logger.EventIds);
        Assert.Equal(["1"], await StoredAsync(books));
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

        var result = await Store(context, First, logger, quick).CreateAsync(books.Ledger, new ExternalId("RACE"), Cancel);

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
        var debited = Assert.IsType<AccountCreated>(await store.CreateAsync(books.Ledger, new ExternalId("debited"), Cancel)).Id;
        var credited = Assert.IsType<AccountCreated>(await store.CreateAsync(books.Ledger, new ExternalId("credited"), Cancel)).Id;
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

    private CoreDbContext Context(Books books) => database.Context(TestCluster.ServerRole, books.Tenant);

    private static AccountStore Store(
        CoreDbContext context,
        DateTimeOffset now,
        CapturingLogger? logger = null,
        AppendSettings? limits = null) =>
        new(context, new FixedTimeProvider(now), limits ?? new AppendSettings(), (ILogger<AccountStore>?)logger ?? NullLogger<AccountStore>.Instance);

    private async Task<Books> BooksAsync(TenantId? tenant = null, LedgerId? ledger = null)
    {
        var books = new Books(tenant ?? new TenantId(Guid.NewGuid()), ledger ?? new LedgerId(Guid.NewGuid()));
        await database.ExecuteAsync(
            "INSERT INTO ledgers (tenant_id, id, external_id, created_at) VALUES (@tenant, @ledger, gen_random_uuid()::text, now())",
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

    private async Task<DateTimeOffset> CreatedAtAsync(Books books) =>
        new(((DateTime)(await database.QueryAsync(
            $"SELECT created_at FROM accounts WHERE tenant_id = '{books.Tenant.Value}' AND ledger_id = '{books.Ledger.Value}'"))
            .Single()[0]!).ToUniversalTime());

    private async Task<(CreateAccountResult Result, Guid RawId)> RaceAsync(Books books, bool commit, CapturingLogger logger)
    {
        var rawId = Guid.NewGuid();
        var application = $"race-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawAccountAsync(raw, transaction, books, rawId);
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString(TestCluster.ServerRole)) { ApplicationName = application };
        await using var context = new CoreDbContext(CoreDbContext.CreateOptions(connection.ConnectionString), books.Tenant);

        var create = Store(context, First, logger, Patient).CreateAsync(books.Ledger, new ExternalId("RACE"), Cancel);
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

    private static async Task InsertRawAccountAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Books books, Guid id)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant::text, true);
            INSERT INTO accounts (tenant_id, ledger_id, id, external_id, created_at)
            VALUES (@tenant, @ledger, @id, 'RACE', now());
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", books.Tenant.Value);
        command.Parameters.AddWithValue("ledger", books.Ledger.Value);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private sealed record Books(TenantId Tenant, LedgerId Ledger);
}
