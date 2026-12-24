namespace Magntre.Ledger;

public sealed record CallerName
{
    public const int MaxLength = 128;

    public CallerName(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Length is 0 or > MaxLength || value.AsSpan().ContainsAnyExceptInRange('!', '~'))
        {
            throw new ArgumentException(
                $"A caller name is 1 to {MaxLength} visible ASCII characters.",
                nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;
}
