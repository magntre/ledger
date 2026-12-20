using Microsoft.EntityFrameworkCore;

namespace Magntre.Core.Persistence.Tests;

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
                context.Set<Ledger>().Add(new Ledger { TenantId = tenant.Value, Id = ledgerId, CreatedAt = DateTimeOffset.UnixEpoch });
                await context.SaveChangesAsync(token);
                throw new InvalidOperationException();
            },
            cancel));

        await using var reader = database.Context(TestCluster.ServerRole, tenant);
        Assert.Null(await new LedgerStore(reader, TimeProvider.System).FindAsync(new LedgerId(ledgerId), cancel));
    }
}
