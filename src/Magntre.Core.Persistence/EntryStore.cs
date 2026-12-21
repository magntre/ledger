namespace Magntre.Core.Persistence;

public sealed class EntryStore(CoreDbContext context, TimeProvider time, EntrySettings settings)
{
    public async Task<AppendResult> AppendAsync(
        LedgerId ledger,
        ExternalId externalId,
        DateOnly postingDate,
        IReadOnlyCollection<EntryLine> lines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(externalId);

        if (postingDate == default)
        {
            throw new ArgumentException("A posting date is required.", nameof(postingDate));
        }

        var entry = new Entry(lines, settings);
        var tenant = context.RequiredTenant.Value;
        var createdAt = WholeMilliseconds(time.GetUtcNow());
        var id = Guid.CreateVersion7(createdAt);

        return await context.InTenantTransactionAsync<AppendResult>(
            async token =>
            {
                context.Set<JournalEntry>().Add(new JournalEntry
                {
                    TenantId = tenant,
                    LedgerId = ledger.Value,
                    Id = id,
                    ExternalId = externalId.Value,
                    PostingDate = postingDate,
                    CreatedAt = createdAt,
                });
                context.Set<JournalLine>().AddRange(entry.Lines.Select((line, position) => new JournalLine
                {
                    TenantId = tenant,
                    LedgerId = ledger.Value,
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
            cancellationToken);
    }

    private static DateTimeOffset WholeMilliseconds(DateTimeOffset instant) =>
        DateTimeOffset.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds());
}
