namespace Magntre.Ledger.Persistence;

public closed record class BalanceResult;

public sealed record BalanceRead(AccountBalance Balance) : BalanceResult;

public sealed record BalanceNoSuchLedger : BalanceResult;

public sealed record BalanceNoSuchAccount : BalanceResult;

public sealed record BalanceTotalTooLarge(CurrencyCode Currency) : BalanceResult;

public sealed record BalanceBusy : BalanceResult;
