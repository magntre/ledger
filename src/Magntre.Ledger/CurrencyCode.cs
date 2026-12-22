using System.Diagnostics.CodeAnalysis;

namespace Magntre.Ledger;

public sealed record CurrencyCode : ISpanParsable<CurrencyCode>
{
    public const int MaxLength = 16;

    private static readonly string InvalidMessage =
        $"A currency code is 1 to {MaxLength} characters: uppercase letters A to Z and digits, starting with a letter, with a single . - or _ allowed between them.";

    private CurrencyCode(string value) => Value = value;

    public string Value { get; }

    public override string ToString() => Value;

    public static CurrencyCode Parse(string s) => Parse(s, null);

    public static CurrencyCode Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan(), provider);
    }

    public static CurrencyCode Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        TryParse(s, provider, out var result) ? result : throw new FormatException(InvalidMessage);

    public static bool TryParse([NotNullWhen(true)] string? s, [MaybeNullWhen(false)] out CurrencyCode result) =>
        TryParse(s, null, out result);

    public static bool TryParse(
        [NotNullWhen(true)] string? s,
        IFormatProvider? provider,
        [MaybeNullWhen(false)] out CurrencyCode result) =>
        TryParse(s.AsSpan(), provider, out result);

    public static bool TryParse(
        ReadOnlySpan<char> s,
        IFormatProvider? provider,
        [MaybeNullWhen(false)] out CurrencyCode result)
    {
        if (HasTheShape(s))
        {
            result = new CurrencyCode(new string(s));
            return true;
        }

        result = null;
        return false;
    }

    private static bool HasTheShape(ReadOnlySpan<char> s)
    {
        if (s.Length is 0 or > MaxLength || !char.IsAsciiLetterUpper(s[0]))
        {
            return false;
        }

        var afterSeparator = false;
        foreach (var c in s[1..])
        {
            if (c is '.' or '-' or '_')
            {
                if (afterSeparator)
                {
                    return false;
                }

                afterSeparator = true;
            }
            else if (char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c))
            {
                afterSeparator = false;
            }
            else
            {
                return false;
            }
        }

        return !afterSeparator;
    }
}
