namespace Magntre.Ledger.Persistence;

internal sealed class JournalEntry
{
    public required Guid TenantId { get; init; }

    public required Guid LedgerId { get; init; }

    public required Guid Id { get; init; }

    public required string ExternalId { get; init; }

    public required DateOnly PostingDate { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public Guid? ReversesEntryId { get; init; }
}
