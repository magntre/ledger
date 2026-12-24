using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

public sealed class LedgerStore(
    LedgerDbContext context,
    CallerName caller,
    TimeProvider time,
    AppendSettings limits,
    ILogger<LedgerStore> logger)
{
    public async Task<CreateLedgerResult> CreateAsync(ExternalId key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await KeyRace.RetryOnceAsync(
                () => ReadOrCreateAsync(tenant, key, cancellationToken),
                AppendFailure.LedgerKeyIndex,
                () => LedgerStoreLog.RetriedAfterRace(logger, tenant));
            if (result is LedgerReplayed replayed)
            {
                LedgerStoreLog.Replayed(logger, tenant, replayed.Id.Value);
            }

            return result;
        }
        catch (Exception failure) when (AppendFailure.IsLockTimeout(failure))
        {
            LedgerStoreLog.Busy(logger, tenant, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new LedgerBusy();
        }
    }

    public async Task<LedgerInfo?> FindAsync(LedgerId id, CancellationToken cancellationToken)
    {
        var ledger = await context.InTenantTransactionAsync(
            token => context.Set<Ledger>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id.Value, token),
            cancellationToken);
        return ledger is null ? null : new LedgerInfo(new LedgerId(ledger.Id), ledger.CreatedAt);
    }

    private Task<CreateLedgerResult> ReadOrCreateAsync(Guid tenant, ExternalId key, CancellationToken cancellationToken) =>
        context.InTenantTransactionAsync<CreateLedgerResult>(
            async token =>
            {
                var stored = await context.Set<Ledger>()
                    .AsNoTracking()
                    .Where(row => row.ExternalId == key.Value)
                    .Select(row => (Guid?)row.Id)
                    .SingleOrDefaultAsync(token);

                if (stored is { } existing)
                {
                    return new LedgerReplayed(new LedgerId(existing));
                }

                var id = Guid.NewGuid();
                context.Set<Ledger>().Add(new Ledger
                {
                    TenantId = tenant,
                    Id = id,
                    ExternalId = key.Value,
                    CreatedAt = time.GetUtcNow(),
                    CreatedBy = caller.Value,
                });
                await context.SaveChangesAsync(token);
                return new LedgerCreated(new LedgerId(id));
            },
            cancellationToken,
            limits);
}
