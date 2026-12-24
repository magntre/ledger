using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

public sealed class AccountStore(
    LedgerDbContext context,
    CallerName caller,
    TimeProvider time,
    AppendSettings limits,
    ILogger<AccountStore> logger)
{
    public async Task<CreateAccountResult> CreateAsync(LedgerId ledger, ExternalId key, BalanceRule rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(key);

        if (!Enum.IsDefined(rule))
        {
            throw new ArgumentOutOfRangeException(nameof(rule), rule, "A balance rule is required.");
        }

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await KeyRace.RetryOnceAsync(
                () => ReadOrCreateAsync(tenant, ledger.Value, key, rule, cancellationToken),
                AppendFailure.AccountKeyIndex,
                () => AccountStoreLog.RetriedAfterRace(logger, tenant, ledger.Value));
            switch (result)
            {
                case AccountReplayed replayed:
                    AccountStoreLog.Replayed(logger, tenant, ledger.Value, replayed.Id.Value);
                    break;
                case AccountConflict conflict:
                    AccountStoreLog.Conflict(logger, tenant, ledger.Value, conflict.Id.Value);
                    break;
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

    private Task<CreateAccountResult> ReadOrCreateAsync(
        Guid tenant,
        Guid ledger,
        ExternalId key,
        BalanceRule rule,
        CancellationToken cancellationToken) =>
        context.InTenantTransactionAsync<CreateAccountResult>(
            async token =>
            {
                var stored = await context.Set<Account>()
                    .AsNoTracking()
                    .Where(row => row.LedgerId == ledger && row.ExternalId == key.Value)
                    .Select(row => new { row.Id, row.BalanceRule })
                    .SingleOrDefaultAsync(token);

                if (stored is not null)
                {
                    var id = new AccountId(stored.Id);
                    return stored.BalanceRule == rule ? new AccountReplayed(id) : new AccountConflict(id);
                }

                var minted = Guid.NewGuid();
                context.Set<Account>().Add(new Account
                {
                    TenantId = tenant,
                    LedgerId = ledger,
                    Id = minted,
                    ExternalId = key.Value,
                    BalanceRule = rule,
                    CreatedAt = time.GetUtcNow(),
                    CreatedBy = caller.Value,
                });
                await context.SaveChangesAsync(token);
                return new AccountCreated(new AccountId(minted));
            },
            cancellationToken,
            limits);
}
