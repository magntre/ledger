namespace Magntre.Core.Persistence;

public sealed record StoredEntry(EntryId Id, DateTimeOffset CreatedAt);
