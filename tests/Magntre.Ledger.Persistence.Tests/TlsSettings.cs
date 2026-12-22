using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public static class TlsSettings
{
    public static TheoryData<string, string> Weak()
    {
        var data = new TheoryData<string, string>
        {
            { "SslMode=Disable", "SSL Mode=Disable" },
            { "sslmode=allow", "SSL Mode=Allow" },
        };
        foreach (var mode in Enum.GetValues<SslMode>().Where(mode => mode != SslMode.VerifyFull))
        {
            data.Add($"SSL Mode={mode}", $"SSL Mode={mode}");
        }

        return data;
    }

    public static TheoryData<string> Strong() => new()
    {
        { "SSL Mode=VerifyFull" },
        { "ssl mode=verifyfull" },
        { "SSL Mode=VerifyFull;Root Certificate=/etc/magntre/ca.crt" },
        { "Timeout=30" },
    };
}
