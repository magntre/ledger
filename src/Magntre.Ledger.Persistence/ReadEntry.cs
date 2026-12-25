namespace Magntre.Ledger.Persistence;

public sealed record ReadEntry(EntryId Id, ExternalId ExternalId, DateOnly PostingDate, IReadOnlyList<EntryLine> Lines, EntryId? Reverses = null, EntryId? ReversedBy = null);

public closed record EntryReadResult;

public sealed record EntryFound(ReadEntry Entry) : EntryReadResult;

public sealed record EntryNoSuchLedger : EntryReadResult;

public sealed record EntryNoSuchEntry : EntryReadResult;

public sealed record EntryReadBusy : EntryReadResult;
