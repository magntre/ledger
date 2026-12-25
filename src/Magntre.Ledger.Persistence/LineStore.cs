using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

public sealed class LineStore(
    LedgerDbContext context,
    AppendSettings limits,
    ILogger<LineStore> logger)
{
    public async Task<AccountLinesResult> AccountLinesAsync(
        LedgerId ledger,
        AccountId account,
        DateOnly from,
        DateOnly to,
        LinePosition? after,
        int size,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        ArgumentOutOfRangeException.ThrowIfEqual(size, int.MaxValue);

        if (from == default || to < from)
        {
            throw new ArgumentException("A period is required.", nameof(from));
        }

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await context.InTenantTransactionAsync(
                token => ReadAsync(tenant, ledger.Value, account.Value, from, to, after, size, token),
                cancellationToken,
                limits);
            Report(tenant, ledger.Value, result);
            return result;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested && AppendFailure.IsLockTimeout(failure))
        {
            LineStoreLog.Busy(logger, tenant, ledger.Value, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new AccountLinesBusy();
        }
    }

    private async Task<AccountLinesResult> ReadAsync(
        Guid tenant,
        Guid ledger,
        Guid account,
        DateOnly from,
        DateOnly to,
        LinePosition? after,
        int size,
        CancellationToken cancellationToken)
    {
        var exists = await context.Set<Account>()
            .AsNoTracking()
            .AnyAsync(row => row.LedgerId == ledger && row.Id == account, cancellationToken);
        if (!exists)
        {
            var hasLedger = await context.Set<Ledger>()
                .AsNoTracking()
                .AnyAsync(row => row.Id == ledger, cancellationToken);
            return hasLedger ? new AccountLinesNoSuchAccount() : new AccountLinesNoSuchLedger();
        }

        var lockedThrough = await LedgerLocks.CurrentAsync(context, ledger, cancellationToken);

        var start = after ?? new LinePosition(from, Guid.Empty, -1);
        var rows = await context.Database.SqlQuery<LineRow>(
            $"""
            SELECT l.entry_id AS "Entry",
                   e.external_id AS "ExternalId",
                   l.posting_date AS "PostingDate",
                   l.position AS "Position",
                   l.side AS "Side",
                   l.amount::text AS "Amount",
                   l.currency AS "Currency"
            FROM lines l
            JOIN entries e ON e.tenant_id = {tenant} AND e.ledger_id = {ledger} AND e.id = l.entry_id
            WHERE l.tenant_id = {tenant} AND l.ledger_id = {ledger} AND l.account_id = {account}
              AND l.posting_date >= {start.PostingDate} AND l.posting_date <= {to}
              AND (l.posting_date, l.entry_id, l.position) > ({start.PostingDate}, {start.Entry}, {start.Position})
            ORDER BY l.posting_date, l.entry_id, l.position
            LIMIT {size + 1}
            """).ToListAsync(cancellationToken);

        LinePosition? next = null;
        if (rows.Count > size)
        {
            rows.RemoveAt(size);
            var last = rows[^1];
            next = new LinePosition(last.PostingDate, last.Entry, last.Position);
        }

        return new AccountLinesRead(new AccountLinePage(
            [.. rows.Select(row => new AccountLine(
                row.Entry,
                new ExternalId(row.ExternalId),
                row.PostingDate,
                (Side)row.Side,
                Int128.Parse(row.Amount, CultureInfo.InvariantCulture),
                CurrencyCode.Parse(row.Currency)))],
            next,
            lockedThrough));
    }

    private void Report(Guid tenant, Guid ledger, AccountLinesResult result)
    {
        switch (result)
        {
            case AccountLinesNoSuchLedger:
                LineStoreLog.NoSuchLedger(logger, tenant, ledger);
                break;
            case AccountLinesNoSuchAccount:
                LineStoreLog.NoSuchAccount(logger, tenant, ledger);
                break;
        }
    }

    private sealed record LineRow(
        Guid Entry,
        string ExternalId,
        DateOnly PostingDate,
        int Position,
        short Side,
        string Amount,
        string Currency);
}
