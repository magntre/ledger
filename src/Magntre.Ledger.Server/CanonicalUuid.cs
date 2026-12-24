namespace Magntre.Ledger.Server;

internal static class CanonicalUuid
{
    public static Guid? Read(string text) =>
        Guid.TryParseExact(text, "D", out var value) && value != Guid.Empty && value.ToString() == text
            ? value
            : null;
}
