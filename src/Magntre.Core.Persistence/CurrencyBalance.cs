namespace Magntre.Core.Persistence;

public sealed record CurrencyBalance(CurrencyCode Currency, long Debits, long Credits)
{
    public long Net => Debits - Credits;
}
