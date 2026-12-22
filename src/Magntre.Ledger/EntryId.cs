namespace Magntre.Ledger;

public sealed record EntryId
{
    public EntryId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("An entry ID cannot be empty.", nameof(value));
        }

        Value = value;
    }

    public Guid Value { get; }

    public override string ToString() => Value.ToString();
}
