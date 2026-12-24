using Microsoft.EntityFrameworkCore;

namespace Magntre.Ledger.Persistence.Tests;

public class TenantTransactionTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    [Fact]
    public async Task WorkThatThrows_RollsBackAndPropagates()
    {
        var cancel = TestContext.Current.CancellationToken;
        var tenant = new TenantId(Guid.NewGuid());
        var ledgerId = Guid.NewGuid();
        await using var context = database.Context(TestCluster.ServerRole, tenant);

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.InTenantTransactionAsync<int>(
            async token =>
            {
                context.Set<Ledger>().Add(new Ledger { TenantId = tenant.Value, Id = ledgerId, ExternalId = "ledger", CreatedAt = DateTimeOffset.UnixEpoch, CreatedBy = Callers.Plugin.Value });
                await context.SaveChangesAsync(token);
                throw new InvalidOperationException();
            },
            cancel));

        await using var reader = database.Context(TestCluster.ServerRole, tenant);
        Assert.Null(await LedgerStores.Create(reader).FindAsync(new LedgerId(ledgerId), cancel));
    }

    [Fact]
    public async Task Limits_AreSetForTheTransactionOnly()
    {
        var cancel = TestContext.Current.CancellationToken;
        var limits = new AppendSettings(TimeSpan.FromMilliseconds(1500), TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(20));
        await using var context = database.Context(TestCluster.ServerRole, new TenantId(Guid.NewGuid()));
        var timeoutsBefore = await TimeoutsAsync(context, cancel);
        var commandBefore = context.Database.GetCommandTimeout();

        var (inside, commandInside) = await context.InTenantTransactionAsync(
            async token => (
                await context.Database
                    .SqlQuery<string>($"SELECT current_setting('lock_timeout') || ' ' || current_setting('statement_timeout') || ' ' || current_setting('idle_in_transaction_session_timeout') AS \"Value\"")
                    .SingleAsync(token),
                context.Database.GetCommandTimeout()),
            cancel,
            limits);

        Assert.Equal("1500ms 7s 20s", inside);
        Assert.Equal(17, commandInside);
        Assert.Equal(timeoutsBefore, await TimeoutsAsync(context, cancel));
        Assert.Equal(commandBefore, context.Database.GetCommandTimeout());
    }

    [Fact]
    public async Task Limits_AreRestoredWhenTheWorkThrows()
    {
        var cancel = TestContext.Current.CancellationToken;
        var limits = new AppendSettings(TimeSpan.FromMilliseconds(1500), TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(20));
        await using var context = database.Context(TestCluster.ServerRole, new TenantId(Guid.NewGuid()));
        var commandBefore = context.Database.GetCommandTimeout();

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.InTenantTransactionAsync<int>(
            _ => throw new InvalidOperationException(),
            cancel,
            limits));

        Assert.Equal(commandBefore, context.Database.GetCommandTimeout());
    }

    private static Task<string> TimeoutsAsync(LedgerDbContext context, CancellationToken cancel) =>
        context.Database
            .SqlQuery<string>($"SELECT current_setting('lock_timeout') || ' ' || current_setting('statement_timeout') || ' ' || current_setting('idle_in_transaction_session_timeout') AS \"Value\"")
            .SingleAsync(cancel);
}
