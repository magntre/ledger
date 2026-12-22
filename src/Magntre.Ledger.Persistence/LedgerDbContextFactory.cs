using Microsoft.EntityFrameworkCore.Design;

namespace Magntre.Ledger.Persistence;

public sealed class LedgerDbContextFactory : IDesignTimeDbContextFactory<LedgerDbContext>
{
    public LedgerDbContext CreateDbContext(string[] args) =>
        new(LedgerDbContext.CreateOptions("Host=design-time-only"), tenant: null);
}
