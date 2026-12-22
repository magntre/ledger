namespace Magntre.Ledger.Persistence;

public sealed record LedgerInfo(LedgerId Id, DateTimeOffset CreatedAt);
