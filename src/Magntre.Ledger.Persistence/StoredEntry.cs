namespace Magntre.Ledger.Persistence;

public sealed record StoredEntry(EntryId Id, DateTimeOffset CreatedAt);
