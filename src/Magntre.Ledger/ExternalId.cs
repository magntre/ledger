using System.Buffers;

namespace Magntre.Ledger;

public sealed record ExternalId
{
    public const int MaxLength = 128;

    private static readonly SearchValues<char> Allowed =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.:/");

    public ExternalId(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Length is 0 or > MaxLength || value.AsSpan().ContainsAnyExcept(Allowed))
        {
            throw new ArgumentException(
                $"An external ID is 1 to {MaxLength} characters from ASCII letters, digits and - _ . : /.",
                nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;
}
