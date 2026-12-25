using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

public sealed class EntryStore(
    LedgerDbContext context,
    CallerName caller,
    TimeProvider time,
    EntrySettings settings,
    AppendSettings limits,
    ILogger<EntryStore> logger)
{
    public Task<AppendResult> AppendAsync(
        LedgerId ledger,
        ExternalId externalId,
        DateOnly postingDate,
        IReadOnlyCollection<EntryLine> lines,
        CancellationToken cancellationToken) =>
        AppendAsync(ledger, externalId, postingDate, lines, reverses: null, cancellationToken);

    public async Task<AppendResult> AppendAsync(
        LedgerId ledger,
        ExternalId externalId,
        DateOnly postingDate,
        IReadOnlyCollection<EntryLine> lines,
        EntryId? reverses,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(externalId);
        ArgumentNullException.ThrowIfNull(lines);

        if (postingDate == default)
        {
            throw new ArgumentException("A posting date is required.", nameof(postingDate));
        }

        var entry = new Entry(lines, new EntrySettings { MaxLines = Math.Max(settings.MaxLines, lines.Count) });
        var content = new EntryContent(postingDate, entry.Lines, reverses);
        var tenant = context.RequiredTenant.Value;

        try
        {
            void Raced() => EntryStoreLog.RetriedAfterRace(logger, tenant, ledger.Value);
            var result = await KeyRace.RetryOnceAsync(
                () => KeyRace.RetryOnceAsync(
                    () => ReadOrAppendRereadingOnRefusalAsync(tenant, ledger.Value, externalId, content, cancellationToken),
                    AppendFailure.ReversalIndex,
                    Raced),
                AppendFailure.EntryKeyIndex,
                Raced);
            Report(tenant, ledger.Value, result);
            return result;
        }
        catch (Exception failure) when (AppendFailure.IsLockTimeout(failure))
        {
            EntryStoreLog.Busy(logger, tenant, ledger.Value, AppendSettings.WholeMilliseconds(limits.LockTimeout));
            return new Busy();
        }
        catch (Exception failure) when (AppendFailure.LockedThrough(failure) is { } lockedThrough)
        {
            EntryStoreLog.PeriodLocked(logger, tenant, ledger.Value);
            return new PeriodLocked(lockedThrough);
        }
        catch (Exception failure) when (AppendFailure.OverdrawnAccount(failure) is { } overdrawn)
        {
            EntryStoreLog.Overdrawn(logger, tenant, ledger.Value);
            return overdrawn;
        }
        catch (Exception failure) when (AppendFailure.IsMissingEntryLedger(failure))
        {
            EntryStoreLog.NoSuchLedger(logger, tenant, ledger.Value);
            return new AppendNoSuchLedger();
        }
        catch (Exception failure) when (AppendFailure.IsMissingLineAccount(failure))
        {
            EntryStoreLog.NoSuchAccount(logger, tenant, ledger.Value);
            return new AppendNoSuchAccount();
        }
    }

    private async Task<AppendResult> ReadOrAppendRereadingOnRefusalAsync(
        Guid tenant,
        Guid ledger,
        ExternalId externalId,
        EntryContent content,
        CancellationToken cancellationToken)
    {
        try
        {
            return await ReadOrAppendAsync(tenant, ledger, externalId, content, cancellationToken);
        }
        catch (Exception failure) when (AppendFailure.LockedThrough(failure) is not null)
        {
            return await ReadOrAppendAsync(tenant, ledger, externalId, content, cancellationToken);
        }
    }

    private Task<AppendResult> ReadOrAppendAsync(
        Guid tenant,
        Guid ledger,
        ExternalId externalId,
        EntryContent content,
        CancellationToken cancellationToken) =>
        context.InTenantTransactionAsync<AppendResult>(
            async token =>
            {
                var stored = await context.Set<JournalEntry>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(row => row.LedgerId == ledger && row.ExternalId == externalId.Value, token);

                if (stored is not null)
                {
                    return await JudgeRepeatAsync(ledger, stored, content, token);
                }

                if (content.Lines.Length > settings.MaxLines)
                {
                    throw new EntryRejectedException(EntryRejectionReason.TooManyLines);
                }

                if (content.Reverses is { } reversed && await RefusedReversalAsync(tenant, ledger, reversed.Value, content, token) is { } refusal)
                {
                    return refusal;
                }

                var createdAt = WholeMilliseconds(time.GetUtcNow());
                var id = Guid.CreateVersion7(createdAt);
                context.Set<JournalEntry>().Add(new JournalEntry
                {
                    TenantId = tenant,
                    LedgerId = ledger,
                    Id = id,
                    ExternalId = externalId.Value,
                    PostingDate = content.PostingDate,
                    CreatedAt = createdAt,
                    CreatedBy = caller.Value,
                    ReversesEntryId = content.Reverses?.Value,
                });
                context.Set<JournalLine>().AddRange(content.Lines.Select((line, position) => new JournalLine
                {
                    TenantId = tenant,
                    LedgerId = ledger,
                    EntryId = id,
                    Position = position,
                    AccountId = line.Account.Value,
                    Amount = line.Money.Amount,
                    Currency = line.Money.Currency.Value,
                    Side = line.Side,
                }));
                await context.SaveChangesAsync(token);
                return new Appended(new StoredEntry(new EntryId(id), createdAt));
            },
            cancellationToken,
            limits);

    private async Task<AppendResult> JudgeRepeatAsync(
        Guid ledger,
        JournalEntry stored,
        EntryContent content,
        CancellationToken cancellationToken)
    {
        var original = new StoredEntry(new EntryId(stored.Id), stored.CreatedAt);
        var rows = context.Set<JournalLine>().AsNoTracking().Where(row => row.LedgerId == ledger && row.EntryId == stored.Id);

        if (await rows.CountAsync(cancellationToken) != content.Lines.Length)
        {
            return new Conflict(original);
        }

        var lines = await rows.OrderBy(row => row.Position).ToListAsync(cancellationToken);
        var storedContent = new EntryContent(
            stored.PostingDate,
            [.. lines.Select(LineOf)],
            stored.ReversesEntryId is { } reverses ? new EntryId(reverses) : null);

        return content.Equals(storedContent) ? new Replayed(original) : new Conflict(original);
    }

    private async Task<AppendResult?> RefusedReversalAsync(
        Guid tenant,
        Guid ledger,
        Guid reversed,
        EntryContent content,
        CancellationToken cancellationToken)
    {
        var entries = context.Set<JournalEntry>().AsNoTracking().Where(row => row.LedgerId == ledger);
        var reversedDate = await entries
            .Where(row => row.Id == reversed)
            .Select(row => (DateOnly?)row.PostingDate)
            .SingleOrDefaultAsync(cancellationToken);

        if (reversedDate is null)
        {
            if (await context.Set<Ledger>().AsNoTracking().AnyAsync(row => row.Id == ledger, cancellationToken))
            {
                return new NoSuchReversedEntry();
            }

            EntryStoreLog.NoSuchLedger(logger, tenant, ledger);
            return new AppendNoSuchLedger();
        }

        var reversedBy = await entries
            .Where(row => row.ReversesEntryId == reversed)
            .Select(row => (Guid?)row.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (reversedBy is { } by)
        {
            return new AlreadyReversed(new EntryId(by));
        }

        var lines = await context.Set<JournalLine>()
            .AsNoTracking()
            .Where(row => row.LedgerId == ledger && row.EntryId == reversed)
            .ToListAsync(cancellationToken);

        if (!Reversal.Mirrors(content.Lines, [.. lines.Select(LineOf)]))
        {
            return new LinesDoNotMirror();
        }

        return content.PostingDate < reversedDate ? new DateBeforeReversedEntry() : null;
    }

    private static EntryLine LineOf(JournalLine row) =>
        new(new AccountId(row.AccountId), new Money(row.Amount, CurrencyCode.Parse(row.Currency)), row.Side);

    private void Report(Guid tenant, Guid ledger, AppendResult result)
    {
        switch (result)
        {
            case Replayed replayed:
                EntryStoreLog.Replayed(logger, tenant, ledger, replayed.Entry.Id.Value);
                break;
            case Conflict conflict:
                EntryStoreLog.Conflicted(logger, tenant, ledger, conflict.Entry.Id.Value);
                break;
            case NoSuchReversedEntry or AlreadyReversed or LinesDoNotMirror or DateBeforeReversedEntry:
                EntryStoreLog.ReversalRefused(logger, tenant, ledger);
                break;
        }
    }

    private static DateTimeOffset WholeMilliseconds(DateTimeOffset instant) =>
        DateTimeOffset.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds());
}
