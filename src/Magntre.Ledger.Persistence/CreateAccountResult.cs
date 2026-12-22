namespace Magntre.Ledger.Persistence;

public closed record class CreateAccountResult;

public sealed record AccountCreated(AccountId Id) : CreateAccountResult;

public sealed record AccountReplayed(AccountId Id) : CreateAccountResult;

public sealed record AccountConflict(AccountId Id) : CreateAccountResult;

public sealed record NoSuchLedger : CreateAccountResult;

public sealed record AccountBusy : CreateAccountResult;
