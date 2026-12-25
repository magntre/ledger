using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

public sealed class BalanceStore(
    LedgerDbContext context,
    AppendSettings limits,
    ILogger<BalanceStore> logger)
{
    public async Task<BalanceResult> BalanceAsync(
        LedgerId ledger,
        AccountId account,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(account);

        if (asOf == default)
        {
            throw new ArgumentException("A balance date is required.", nameof(asOf));
        }

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await context.InTenantTransactionAsync(
                token => ReadAsync(tenant, ledger.Value, account.Value, asOf, token),
                cancellationToken,
                limits);
            Report(tenant, ledger.Value, result);
            return result;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested && AppendFailure.IsLockTimeout(failure))
        {
            BalanceStoreLog.Busy(logger, tenant, ledger.Value, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new BalanceBusy();
        }
    }

    private async Task<BalanceResult> ReadAsync(Guid tenant, Guid ledger, Guid account, DateOnly asOf, CancellationToken cancellationToken)
    {
        var exists = await context.Set<Account>()
            .AsNoTracking()
            .AnyAsync(row => row.LedgerId == ledger && row.Id == account, cancellationToken);
        if (!exists)
        {
            var hasLedger = await context.Set<Ledger>()
                .AsNoTracking()
                .AnyAsync(row => row.Id == ledger, cancellationToken);
            return hasLedger ? new BalanceNoSuchAccount() : new BalanceNoSuchLedger();
        }

        var lockedThrough = await LedgerLocks.CurrentAsync(context, ledger, cancellationToken);

        var rows = await context.Database.SqlQuery<TotalsRow>(
            $"""
            SELECT currency AS "Currency",
                   COALESCE(SUM(amount) FILTER (WHERE side = 1), 0)::text AS "Debits",
                   COALESCE(SUM(amount) FILTER (WHERE side = 2), 0)::text AS "Credits"
            FROM lines
            WHERE tenant_id = {tenant} AND ledger_id = {ledger} AND account_id = {account} AND posting_date <= {asOf}
            GROUP BY currency
            ORDER BY currency COLLATE "C"
            """).ToListAsync(cancellationToken);

        var currencies = new List<CurrencyBalance>(rows.Count);
        foreach (var row in rows)
        {
            var currency = CurrencyCode.Parse(row.Currency);
            if (!BalanceTotals.TryParse(row.Debits, out var debits) || !BalanceTotals.TryParse(row.Credits, out var credits))
            {
                return new BalanceTotalTooLarge(currency);
            }

            currencies.Add(new CurrencyBalance(currency, debits, credits));
        }

        return new BalanceRead(new AccountBalance(asOf, lockedThrough, currencies));
    }

    private void Report(Guid tenant, Guid ledger, BalanceResult result)
    {
        switch (result)
        {
            case BalanceNoSuchLedger:
                BalanceStoreLog.NoSuchLedger(logger, tenant, ledger);
                break;
            case BalanceNoSuchAccount:
                BalanceStoreLog.NoSuchAccount(logger, tenant, ledger);
                break;
            case BalanceTotalTooLarge:
                BalanceStoreLog.TotalTooLarge(logger, tenant, ledger);
                break;
        }
    }

    private sealed record TotalsRow(string Currency, string Debits, string Credits);
}
