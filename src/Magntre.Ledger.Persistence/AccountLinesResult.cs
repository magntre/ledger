namespace Magntre.Ledger.Persistence;

public closed record AccountLinesResult;

public sealed record AccountLinesRead(AccountLinePage Page) : AccountLinesResult;

public sealed record AccountLinesNoSuchLedger : AccountLinesResult;

public sealed record AccountLinesNoSuchAccount : AccountLinesResult;

public sealed record AccountLinesBusy : AccountLinesResult;
