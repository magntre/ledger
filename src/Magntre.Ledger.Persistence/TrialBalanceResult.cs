namespace Magntre.Ledger.Persistence;

public closed record class TrialBalanceResult;

public sealed record TrialBalanceRead(TrialBalance Balance) : TrialBalanceResult;

public sealed record TrialBalanceNoSuchLedger : TrialBalanceResult;

public sealed record TrialBalanceTooManyRows(int MaxRows) : TrialBalanceResult;

public sealed record TrialBalanceTotalTooLarge(AccountId Account, CurrencyCode Currency) : TrialBalanceResult;

public sealed record TrialBalanceBusy : TrialBalanceResult;
