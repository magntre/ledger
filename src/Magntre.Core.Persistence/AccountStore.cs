using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Core.Persistence;

public sealed class AccountStore(
    CoreDbContext context,
    TimeProvider time,
    AppendSettings limits,
    ILogger<AccountStore> logger)
{
    public async Task<CreateAccountResult> CreateAsync(LedgerId ledger, ExternalId key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(key);

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await ReadOrCreateWithOneRetryAsync(tenant, ledger.Value, key, cancellationToken);
            if (result is AccountReplayed replayed)
            {
                AccountStoreLog.Replayed(logger, tenant, ledger.Value, replayed.Id.Value);
            }

            return result;
        }
        catch (Exception failure) when (AppendFailure.IsLockTimeout(failure))
        {
            AccountStoreLog.Busy(logger, tenant, ledger.Value, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new AccountBusy();
        }
        catch (Exception failure) when (AppendFailure.IsMissingLedger(failure))
        {
            AccountStoreLog.NoSuchLedger(logger, tenant, ledger.Value);
            return new NoSuchLedger();
        }
    }

    private async Task<CreateAccountResult> ReadOrCreateWithOneRetryAsync(
        Guid tenant,
        Guid ledger,
        ExternalId key,
        CancellationToken cancellationToken)
    {
        try
        {
            return await ReadOrCreateAsync(tenant, ledger, key, cancellationToken);
        }
        catch (Exception failure) when (AppendFailure.IsAccountKeyCollision(failure))
        {
            AccountStoreLog.RetriedAfterRace(logger, tenant, ledger);
            return await ReadOrCreateAsync(tenant, ledger, key, cancellationToken);
        }
    }

    private Task<CreateAccountResult> ReadOrCreateAsync(
        Guid tenant,
        Guid ledger,
        ExternalId key,
        CancellationToken cancellationToken) =>
        context.InTenantTransactionAsync<CreateAccountResult>(
            async token =>
            {
                var stored = await context.Set<Account>()
                    .AsNoTracking()
                    .Where(row => row.LedgerId == ledger && row.ExternalId == key.Value)
                    .Select(row => (Guid?)row.Id)
                    .SingleOrDefaultAsync(token);

                if (stored is { } existing)
                {
                    return new AccountReplayed(new AccountId(existing));
                }

                var id = Guid.NewGuid();
                context.Set<Account>().Add(new Account
                {
                    TenantId = tenant,
                    LedgerId = ledger,
                    Id = id,
                    ExternalId = key.Value,
                    CreatedAt = time.GetUtcNow(),
                });
                await context.SaveChangesAsync(token);
                return new AccountCreated(new AccountId(id));
            },
            cancellationToken,
            limits);
}
