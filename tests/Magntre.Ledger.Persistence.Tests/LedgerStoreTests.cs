using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public class LedgerStoreTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private static readonly DateTimeOffset First = new(2026, 12, 19, 9, 30, 0, 123, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = First.AddHours(5);
    private static readonly AppendSettings Patient = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));

    [Fact]
    public async Task Create_ThenFind_ReturnsTheLedgerWithItsCreationTime()
    {
        var tenant = new TenantId(Guid.NewGuid());
        await using var writer = database.Context(TestCluster.ServerRole, tenant);
        var created = Assert.IsType<LedgerCreated>(
            await LedgerStores.Create(writer, new FixedTimeProvider(First)).CreateAsync(new ExternalId("main"), Cancel));

        await using var reader = database.Context(TestCluster.ServerRole, tenant);
        var found = await LedgerStores.Create(reader).FindAsync(created.Id, Cancel);

        Assert.Equal(4, created.Id.Value.Version);
        Assert.Equal(new LedgerInfo(created.Id, First), found);
    }

    [Fact]
    public async Task Find_UnknownLedger_ReturnsNull()
    {
        await using var context = database.Context(TestCluster.ServerRole, new TenantId(Guid.NewGuid()));

        var found = await LedgerStores.Create(context).FindAsync(new LedgerId(Guid.NewGuid()), Cancel);

        Assert.Null(found);
    }

    [Fact]
    public async Task Repeat_OfTheSameKey_ReturnsTheStoredLedgerAndChangesNothing()
    {
        var tenant = new TenantId(Guid.NewGuid());
        var logger = new CapturingLogger();
        await using var context = database.Context(TestCluster.ServerRole, tenant);
        var created = Assert.IsType<LedgerCreated>(await LedgerStores.Create(context, new FixedTimeProvider(First)).CreateAsync(new ExternalId("main"), Cancel));

        var repeat = await LedgerStores.Create(context, new FixedTimeProvider(Later), logger: logger).CreateAsync(new ExternalId("main"), Cancel);

        Assert.Equal(new LedgerReplayed(created.Id), repeat);
        Assert.Equal([41], logger.EventIds);
        var message = Assert.Single(logger.Messages);
        Assert.Contains(created.Id.Value.ToString(), message);
        Assert.DoesNotContain("main", message);
        Assert.Equal(["1"], await StoredAsync(tenant));
        Assert.Equal(new LedgerInfo(created.Id, First), await LedgerStores.Create(context).FindAsync(created.Id, Cancel));
    }

    [Fact]
    public async Task DifferentKeys_InOneTenant_AreTwoLedgers()
    {
        var tenant = new TenantId(Guid.NewGuid());
        await using var context = database.Context(TestCluster.ServerRole, tenant);
        var store = LedgerStores.Create(context);

        var first = await store.CreateAsync(new ExternalId("main"), Cancel);
        var second = await store.CreateAsync(new ExternalId("other"), Cancel);

        Assert.NotEqual(Assert.IsType<LedgerCreated>(first).Id, Assert.IsType<LedgerCreated>(second).Id);
        Assert.Equal(["2"], await StoredAsync(tenant));
    }

    [Fact]
    public async Task SameKey_InTwoTenants_IsTwoLedgers()
    {
        var mine = new TenantId(Guid.NewGuid());
        var theirs = new TenantId(Guid.NewGuid());
        await using var mineContext = database.Context(TestCluster.ServerRole, mine);
        await using var theirsContext = database.Context(TestCluster.ServerRole, theirs);

        var first = await LedgerStores.Create(mineContext).CreateAsync(new ExternalId("main"), Cancel);
        var second = await LedgerStores.Create(theirsContext).CreateAsync(new ExternalId("main"), Cancel);

        Assert.NotEqual(Assert.IsType<LedgerCreated>(first).Id, Assert.IsType<LedgerCreated>(second).Id);
        Assert.Equal(["1"], await StoredAsync(mine));
        Assert.Equal(["1"], await StoredAsync(theirs));
    }

    [Fact]
    public async Task Race_WhenTheOtherCreateCommits_IsAnsweredAsARepeatOfIt()
    {
        var tenant = new TenantId(Guid.NewGuid());
        var logger = new CapturingLogger();

        var (result, rawId) = await RaceAsync(tenant, commit: true, logger);

        Assert.Equal(new LedgerReplayed(new LedgerId(rawId)), result);
        Assert.Equal([42, 41], logger.EventIds);
        Assert.Equal(["1"], await StoredAsync(tenant));
    }

    [Fact]
    public async Task Race_WhenTheOtherCreateRollsBack_CreatesTheLedger()
    {
        var tenant = new TenantId(Guid.NewGuid());
        var logger = new CapturingLogger();

        var (result, rawId) = await RaceAsync(tenant, commit: false, logger);

        var created = Assert.IsType<LedgerCreated>(result);
        Assert.NotEqual(rawId, created.Id.Value);
        Assert.Empty(logger.EventIds);
        Assert.Equal(["1"], await StoredAsync(tenant));
    }

    [Fact]
    public async Task Create_WhileAnotherTransactionHoldsTheKey_IsBusyOnceTheLockTimeoutPasses()
    {
        var tenant = new TenantId(Guid.NewGuid());
        var logger = new CapturingLogger();
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawLedgerAsync(raw, transaction, tenant, Guid.NewGuid());
        await using var context = database.Context(TestCluster.ServerRole, tenant);
        var quick = new AppendSettings(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

        var result = await LedgerStores.Create(context, new FixedTimeProvider(First), quick, logger).CreateAsync(new ExternalId("RACE"), Cancel);

        Assert.Equal(new LedgerBusy(), result);
        Assert.Equal([43], logger.EventIds);
        await transaction.RollbackAsync(Cancel);
        Assert.Equal(["0"], await StoredAsync(tenant));
    }

    [Fact]
    public async Task AnAccount_CanBeCreatedInALedgerCreatedThroughTheStore()
    {
        var tenant = new TenantId(Guid.NewGuid());
        await using var context = database.Context(TestCluster.ServerRole, tenant);
        var ledger = Assert.IsType<LedgerCreated>(await LedgerStores.Create(context).CreateAsync(new ExternalId("main"), Cancel)).Id;
        var accounts = new AccountStore(context, Callers.Plugin, TimeProvider.System, new AppendSettings(), NullLogger<AccountStore>.Instance);

        var account = await accounts.CreateAsync(ledger, new ExternalId("cash"), BalanceRule.None, Cancel);

        Assert.IsType<AccountCreated>(account);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task<List<string>> StoredAsync(TenantId tenant) =>
        (await database.QueryAsync($"SELECT count(*)::text FROM ledgers WHERE tenant_id = '{tenant.Value}'"))
        .Select(row => (string)row[0]!)
        .ToList();

    private async Task<(CreateLedgerResult Result, Guid RawId)> RaceAsync(TenantId tenant, bool commit, CapturingLogger logger)
    {
        var rawId = Guid.NewGuid();
        var application = $"race-{Guid.NewGuid()}";
        await using var raw = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await raw.BeginTransactionAsync(Cancel);
        await InsertRawLedgerAsync(raw, transaction, tenant, rawId);
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString(TestCluster.ServerRole)) { ApplicationName = application };
        await using var context = new LedgerDbContext(LedgerDbContext.CreateOptions(connection.ConnectionString), tenant);

        var create = LedgerStores.Create(context, new FixedTimeProvider(First), Patient, logger).CreateAsync(new ExternalId("RACE"), Cancel);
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

    private static async Task InsertRawLedgerAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, TenantId tenant, Guid id)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant::text, true);
            INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES (@tenant, @id, 'RACE', now(), 'seed');
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteNonQueryAsync(Cancel);
    }
}
