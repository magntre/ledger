namespace Magntre.Core.Persistence;

public sealed record AccountBalance(DateOnly AsOf, DateOnly? LockedThrough, IReadOnlyList<CurrencyBalance> Currencies)
{
    public bool IsFinal => LockedThrough is { } through && AsOf <= through;
}
