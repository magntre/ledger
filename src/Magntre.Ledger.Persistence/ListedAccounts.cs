namespace Magntre.Ledger.Persistence;

public sealed record ListedAccount(Guid Id, ExternalId ExternalId, BalanceRule BalanceRule);

public sealed record AccountPage(IReadOnlyList<ListedAccount> Accounts, ExternalId? Next);

public closed record AccountListResult;

public sealed record AccountListRead(AccountPage Page) : AccountListResult;

public sealed record AccountListNoSuchLedger : AccountListResult;

public sealed record AccountListBusy : AccountListResult;
