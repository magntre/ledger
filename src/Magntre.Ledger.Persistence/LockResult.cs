namespace Magntre.Ledger.Persistence;

public closed record class LockResult;

public sealed record Locked(DateOnly Through) : LockResult;

public sealed record AlreadyLocked(DateOnly Through) : LockResult;

public sealed record LockDateTooLate(DateOnly Latest) : LockResult;

public sealed record LockNoSuchLedger : LockResult;

public sealed record LockBusy : LockResult;
