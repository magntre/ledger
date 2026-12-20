using Microsoft.EntityFrameworkCore;

namespace Magntre.Core.Persistence;

public sealed class LedgerStore(CoreDbContext context, TimeProvider time)
{
    public async Task<LedgerId> CreateAsync(CancellationToken cancellationToken)
    {
        var ledger = new Ledger { TenantId = context.RequiredTenant.Value, Id = Guid.NewGuid(), CreatedAt = time.GetUtcNow() };
        return await context.InTenantTransactionAsync(
            async token =>
            {
                context.Set<Ledger>().Add(ledger);
                await context.SaveChangesAsync(token);
                return new LedgerId(ledger.Id);
            },
            cancellationToken);
    }

    public async Task<LedgerInfo?> FindAsync(LedgerId id, CancellationToken cancellationToken)
    {
        var ledger = await context.InTenantTransactionAsync(
            token => context.Set<Ledger>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id.Value, token),
            cancellationToken);
        return ledger is null ? null : new LedgerInfo(new LedgerId(ledger.Id), ledger.CreatedAt);
    }
}
