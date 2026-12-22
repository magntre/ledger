namespace Magntre.Ledger.Persistence;

internal sealed class JournalLine
{
    public required Guid TenantId { get; init; }

    public required Guid LedgerId { get; init; }

    public required Guid EntryId { get; init; }

    public required int Position { get; init; }

    public required Guid AccountId { get; init; }

    public required Int128 Amount { get; init; }

    public required string Currency { get; init; }

    public required Side Side { get; init; }
}
