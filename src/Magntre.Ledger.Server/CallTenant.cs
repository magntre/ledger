namespace Magntre.Ledger.Server;

internal static class CallTenant
{
    public static TenantId? Read(string text) =>
        Guid.TryParseExact(text, "D", out var value) && value != Guid.Empty && value.ToString() == text
            ? new TenantId(value)
            : null;
}
