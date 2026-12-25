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

    public async Task<TrialBalanceResult> TrialBalanceAsync(
        LedgerId ledger,
        DateOnly asOf,
        int maxRows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRows, 1);
        ArgumentOutOfRangeException.ThrowIfEqual(maxRows, int.MaxValue);

        if (asOf == default)
        {
            throw new ArgumentException("A balance date is required.", nameof(asOf));
        }

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await context.InTenantTransactionAsync(
                token => ReadTrialAsync(tenant, ledger.Value, asOf, maxRows, token),
                cancellationToken,
                limits);
            Report(tenant, ledger.Value, result);
            return result;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested && AppendFailure.IsLockTimeout(failure))
        {
            BalanceStoreLog.TrialBusy(logger, tenant, ledger.Value, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new TrialBalanceBusy();
        }
    }

    private async Task<TrialBalanceResult> ReadTrialAsync(Guid tenant, Guid ledger, DateOnly asOf, int maxRows, CancellationToken cancellationToken)
    {
        var hasLedger = await context.Set<Ledger>()
            .AsNoTracking()
            .AnyAsync(row => row.Id == ledger, cancellationToken);
        if (!hasLedger)
        {
            return new TrialBalanceNoSuchLedger();
        }

        var lockedThrough = await LedgerLocks.CurrentAsync(context, ledger, cancellationToken);

        var rows = await context.Database.SqlQuery<TrialRow>(
            $"""
            SELECT t.account_id AS "Account",
                   a.external_id AS "ExternalId",
                   t.currency AS "Currency",
                   t.debits::text AS "Debits",
                   t.credits::text AS "Credits"
            FROM (
                SELECT account_id,
                       currency,
                       COALESCE(SUM(amount) FILTER (WHERE side = 1), 0) AS debits,
                       COALESCE(SUM(amount) FILTER (WHERE side = 2), 0) AS credits
                FROM lines
                WHERE tenant_id = {tenant} AND ledger_id = {ledger} AND posting_date <= {asOf}
                GROUP BY account_id, currency
            ) t
            JOIN accounts a ON a.tenant_id = {tenant} AND a.ledger_id = {ledger} AND a.id = t.account_id
            ORDER BY a.external_id COLLATE "C", t.currency COLLATE "C"
            LIMIT {maxRows + 1}
            """).ToListAsync(cancellationToken);

        if (rows.Count > maxRows)
        {
            return new TrialBalanceTooManyRows(maxRows);
        }

        var read = new List<TrialBalanceRow>(rows.Count);
        foreach (var row in rows)
        {
            var currency = CurrencyCode.Parse(row.Currency);
            if (!BalanceTotals.TryParse(row.Debits, out var debits) || !BalanceTotals.TryParse(row.Credits, out var credits))
            {
                return new TrialBalanceTotalTooLarge(new AccountId(row.Account), currency);
            }

            read.Add(new TrialBalanceRow(new AccountId(row.Account), new ExternalId(row.ExternalId), new CurrencyBalance(currency, debits, credits)));
        }

        return new TrialBalanceRead(new TrialBalance(asOf, lockedThrough, read));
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

    private void Report(Guid tenant, Guid ledger, TrialBalanceResult result)
    {
        switch (result)
        {
            case TrialBalanceNoSuchLedger:
                BalanceStoreLog.TrialNoSuchLedger(logger, tenant, ledger);
                break;
            case TrialBalanceTooManyRows tooMany:
                BalanceStoreLog.TrialTooManyRows(logger, tenant, ledger, tooMany.MaxRows);
                break;
            case TrialBalanceTotalTooLarge:
                BalanceStoreLog.TrialTotalTooLarge(logger, tenant, ledger);
                break;
        }
    }

    private sealed record TrialRow(Guid Account, string ExternalId, string Currency, string Debits, string Credits);

    private sealed record TotalsRow(string Currency, string Debits, string Credits);
}
