using Microsoft.EntityFrameworkCore;

namespace Magntre.Ledger.Persistence;

internal static class LedgerLocks
{
    public static Task<DateOnly?> CurrentAsync(LedgerDbContext context, Guid ledger, CancellationToken cancellationToken) =>
        context.Set<LedgerLock>()
            .AsNoTracking()
            .Where(row => row.LedgerId == ledger)
            .OrderByDescending(row => row.ThroughDate)
            .Select(row => (DateOnly?)row.ThroughDate)
            .FirstOrDefaultAsync(cancellationToken);
}
