using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Core.Persistence;

public sealed class PeriodLockStore(
    CoreDbContext context,
    TimeProvider time,
    AppendSettings limits,
    ILogger<PeriodLockStore> logger)
{
    private const string LockKeyPrefix = "magntre.ledger-lock:";

    public async Task<LockResult> LockAsync(LedgerId ledger, DateOnly through, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);

        if (through == default)
        {
            throw new ArgumentException("A lock date is required.", nameof(through));
        }

        var latest = LockDates.Latest(time.GetUtcNow());
        if (through > latest)
        {
            return new LockDateTooLate(latest);
        }

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await LockInTransactionAsync(tenant, ledger.Value, through, cancellationToken);
            Report(tenant, ledger.Value, result);
            return result;
        }
        catch (Exception failure) when (AppendFailure.IsLockTimeout(failure))
        {
            PeriodLockStoreLog.Busy(logger, tenant, ledger.Value, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new LockBusy();
        }
        catch (Exception failure) when (AppendFailure.IsMissingLockLedger(failure))
        {
            PeriodLockStoreLog.NoSuchLedger(logger, tenant, ledger.Value);
            return new LockNoSuchLedger();
        }
    }

    public async Task<DateOnly?> LockedThroughAsync(LedgerId ledger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);

        return await context.InTenantTransactionAsync(
            token => CurrentAsync(ledger.Value, token),
            cancellationToken);
    }

    private Task<LockResult> LockInTransactionAsync(Guid tenant, Guid ledger, DateOnly through, CancellationToken cancellationToken) =>
        context.InTenantTransactionAsync<LockResult>(
            async token =>
            {
                if (await CurrentAsync(ledger, token) is { } covered && covered >= through)
                {
                    return new AlreadyLocked(covered);
                }

                await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({LockKeyPrefix} || {tenant}::text || ':' || {ledger}::text, 0))", token);

                if (await CurrentAsync(ledger, token) is { } current && current >= through)
                {
                    return new AlreadyLocked(current);
                }

                context.Set<LedgerLock>().Add(new LedgerLock
                {
                    TenantId = tenant,
                    LedgerId = ledger,
                    ThroughDate = through,
                    CreatedAt = time.GetUtcNow(),
                });
                await context.SaveChangesAsync(token);
                return new Locked(through);
            },
            cancellationToken,
            limits);

    private Task<DateOnly?> CurrentAsync(Guid ledger, CancellationToken cancellationToken) =>
        context.Set<LedgerLock>()
            .AsNoTracking()
            .Where(row => row.LedgerId == ledger)
            .OrderByDescending(row => row.ThroughDate)
            .Select(row => (DateOnly?)row.ThroughDate)
            .FirstOrDefaultAsync(cancellationToken);

    private void Report(Guid tenant, Guid ledger, LockResult result)
    {
        switch (result)
        {
            case Locked:
                PeriodLockStoreLog.Locked(logger, tenant, ledger);
                break;
            case AlreadyLocked:
                PeriodLockStoreLog.AlreadyLocked(logger, tenant, ledger);
                break;
        }
    }
}
