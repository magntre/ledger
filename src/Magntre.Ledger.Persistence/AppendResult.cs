namespace Magntre.Ledger.Persistence;

public closed record class AppendResult;

public sealed record Appended(StoredEntry Entry) : AppendResult;

public sealed record Replayed(StoredEntry Entry) : AppendResult;

public sealed record Conflict(StoredEntry Entry) : AppendResult;

public sealed record Busy : AppendResult;

public sealed record PeriodLocked(DateOnly LockedThrough) : AppendResult;

public sealed record Overdrawn(AccountId Account, CurrencyCode Currency) : AppendResult;

public sealed record AppendNoSuchLedger : AppendResult;

public sealed record AppendNoSuchAccount : AppendResult;

public sealed record NoSuchReversedEntry : AppendResult;

public sealed record AlreadyReversed(EntryId ReversedBy) : AppendResult;

public sealed record LinesDoNotMirror : AppendResult;

public sealed record DateBeforeReversedEntry : AppendResult;
