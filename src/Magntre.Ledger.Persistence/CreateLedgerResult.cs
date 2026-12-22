namespace Magntre.Ledger.Persistence;

public closed record class CreateLedgerResult;

public sealed record LedgerCreated(LedgerId Id) : CreateLedgerResult;

public sealed record LedgerReplayed(LedgerId Id) : CreateLedgerResult;

public sealed record LedgerBusy : CreateLedgerResult;
