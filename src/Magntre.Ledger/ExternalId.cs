using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace Magntre.Ledger;

public sealed record ExternalId
{
    public const int MaxLength = 128;

    private static readonly SearchValues<char> Allowed =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.:/");

    public ExternalId(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!HasTheShape(value))
        {
            throw new ArgumentException(
                $"An external ID is 1 to {MaxLength} characters from ASCII letters, digits and - _ . : /.",
                nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;

    public static bool TryParse([NotNullWhen(true)] string? value, [NotNullWhen(true)] out ExternalId? id)
    {
        id = value is not null && HasTheShape(value) ? new ExternalId(value) : null;
        return id is not null;
    }

    private static bool HasTheShape(string value) =>
        value.Length is > 0 and <= MaxLength && !value.AsSpan().ContainsAnyExcept(Allowed);
}
