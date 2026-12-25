using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

public sealed class EntryReadStore(
    LedgerDbContext context,
    AppendSettings limits,
    ILogger<EntryReadStore> logger)
{
    public async Task<EntryReadResult> ReadAsync(LedgerId ledger, EntryId entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(entry);

        var tenant = context.RequiredTenant.Value;

        try
        {
            var result = await context.InTenantTransactionAsync(
                token => FindAsync(ledger.Value, entry.Value, token),
                cancellationToken,
                limits);
            switch (result)
            {
                case EntryNoSuchLedger:
                    EntryReadStoreLog.NoSuchLedger(logger, tenant, ledger.Value);
                    break;
                case EntryNoSuchEntry:
                    EntryReadStoreLog.NoSuchEntry(logger, tenant, ledger.Value);
                    break;
            }

            return result;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested && AppendFailure.IsLockTimeout(failure))
        {
            EntryReadStoreLog.Busy(logger, tenant, ledger.Value, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new EntryReadBusy();
        }
    }

    private async Task<EntryReadResult> FindAsync(Guid ledger, Guid entry, CancellationToken cancellationToken)
    {
        var stored = await context.Set<JournalEntry>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.LedgerId == ledger && row.Id == entry, cancellationToken);

        if (stored is null)
        {
            return await context.Set<Ledger>().AsNoTracking().AnyAsync(row => row.Id == ledger, cancellationToken)
                ? new EntryNoSuchEntry()
                : new EntryNoSuchLedger();
        }

        var lines = await context.Set<JournalLine>()
            .AsNoTracking()
            .Where(row => row.LedgerId == ledger && row.EntryId == entry)
            .OrderBy(row => row.Position)
            .ToListAsync(cancellationToken);

        var reversedBy = await context.Set<JournalEntry>()
            .AsNoTracking()
            .Where(row => row.LedgerId == ledger && row.ReversesEntryId == entry)
            .Select(row => (Guid?)row.Id)
            .SingleOrDefaultAsync(cancellationToken);

        return new EntryFound(new ReadEntry(
            new EntryId(stored.Id),
            new ExternalId(stored.ExternalId),
            stored.PostingDate,
            [.. lines.Select(row => new EntryLine(
                new AccountId(row.AccountId),
                new Money(row.Amount, CurrencyCode.Parse(row.Currency)),
                row.Side))],
            stored.ReversesEntryId is { } reverses ? new EntryId(reverses) : null,
            reversedBy is { } by ? new EntryId(by) : null));
    }
}
