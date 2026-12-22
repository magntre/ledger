namespace Magntre.Ledger;

public sealed record Money
{
    public Money(Int128 amount, CurrencyCode currency)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        ArgumentNullException.ThrowIfNull(currency);
        Amount = amount;
        Currency = currency;
    }

    public Int128 Amount { get; }

    public CurrencyCode Currency { get; }

    public Money Add(Money other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (other.Currency != Currency)
        {
            throw new InvalidOperationException("Amounts in different currencies cannot be added.");
        }

        return new Money(Amount + other.Amount, Currency);
    }
}
