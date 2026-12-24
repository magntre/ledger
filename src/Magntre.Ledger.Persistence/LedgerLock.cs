namespace Magntre.Ledger.Persistence;

internal sealed class LedgerLock
{
    public required Guid TenantId { get; init; }

    public required Guid LedgerId { get; init; }

    public required DateOnly ThroughDate { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }
}
