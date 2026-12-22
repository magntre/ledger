namespace Magntre.Ledger.Persistence;

public sealed record CurrencyBalance(CurrencyCode Currency, Int128 Debits, Int128 Credits)
{
    public Int128 Net => Debits - Credits;
}
