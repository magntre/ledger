namespace Magntre.Ledger.Persistence;

internal sealed class Account
{
    public required Guid TenantId { get; init; }

    public required Guid LedgerId { get; init; }

    public required Guid Id { get; init; }

    public required string ExternalId { get; init; }

    public required BalanceRule BalanceRule { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }
}
