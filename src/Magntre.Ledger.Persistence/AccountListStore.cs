using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

public sealed class AccountListStore(
    LedgerDbContext context,
    AppendSettings limits,
    ILogger<AccountListStore> logger)
{
    public async Task<AccountListResult> ListAsync(
        LedgerId ledger,
        ExternalId? after,
        int size,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        ArgumentOutOfRangeException.ThrowIfEqual(size, int.MaxValue);

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await context.InTenantTransactionAsync(
                token => ReadAsync(ledger.Value, after, size, token),
                cancellationToken,
                limits);
            if (result is AccountListNoSuchLedger)
            {
                AccountListStoreLog.NoSuchLedger(logger, tenant, ledger.Value);
            }

            return result;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested && AppendFailure.IsLockTimeout(failure))
        {
            AccountListStoreLog.Busy(logger, tenant, ledger.Value, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new AccountListBusy();
        }
    }

    private async Task<AccountListResult> ReadAsync(Guid ledger, ExternalId? after, int size, CancellationToken cancellationToken)
    {
        var start = after?.Value ?? string.Empty;
        var rows = await context.Set<Account>()
            .AsNoTracking()
            .Where(row => row.LedgerId == ledger && row.ExternalId.CompareTo(start) > 0)
            .OrderBy(row => row.ExternalId)
            .Take(size + 1)
            .ToListAsync(cancellationToken);

        if (rows.Count == 0
            && !await context.Set<Ledger>().AsNoTracking().AnyAsync(row => row.Id == ledger, cancellationToken))
        {
            return new AccountListNoSuchLedger();
        }

        ExternalId? next = null;
        if (rows.Count > size)
        {
            rows.RemoveAt(size);
            next = new ExternalId(rows[^1].ExternalId);
        }

        return new AccountListRead(new AccountPage(
            [.. rows.Select(row => new ListedAccount(row.Id, new ExternalId(row.ExternalId), row.BalanceRule))],
            next));
    }
}
