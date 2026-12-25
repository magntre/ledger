namespace Magntre.Ledger.Persistence;

public sealed record TrialBalance(DateOnly AsOf, DateOnly? LockedThrough, IReadOnlyList<TrialBalanceRow> Rows)
{
    public bool IsFinal => LockedThrough is { } through && AsOf <= through;
}

public sealed record TrialBalanceRow(AccountId Account, ExternalId ExternalId, CurrencyBalance Balance);
