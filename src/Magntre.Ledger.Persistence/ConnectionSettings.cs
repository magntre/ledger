using System.Diagnostics.CodeAnalysis;
using Npgsql;

namespace Magntre.Ledger.Persistence;

internal static class ConnectionSettings
{
    public static bool TryRead(
        string variable,
        string? connectionString,
        bool allowInsecure,
        [NotNullWhen(true)] out NpgsqlConnectionStringBuilder? builder,
        [NotNullWhen(false)] out string? error)
    {
        builder = null;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            error = $"{variable} is not set.";
            return false;
        }

        NpgsqlConnectionStringBuilder parsed;
        try
        {
            parsed = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            error = $"{variable} is not a valid connection string.";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.Password) || !string.IsNullOrEmpty(parsed.SslPassword))
        {
            error = $"{variable} must not contain a password or a key passphrase. Pass the password in a password file (PGPASSFILE, or the default pgpass location); keep a certificate's passphrase out of the connection string.";
            return false;
        }

        if (!parsed.ShouldSerialize("SSL Mode"))
        {
            parsed.SslMode = SslMode.VerifyFull;
        }

        if (!allowInsecure && parsed.SslMode != SslMode.VerifyFull)
        {
            error = $"{variable} sets SSL Mode={parsed.SslMode}, which does not check the server's certificate and host name, and the ledger refuses it. Leave SSL Mode out or set SSL Mode=VerifyFull. If the server's certificate comes from a private certificate authority, add Root Certificate=<file>. The help of the command says where TLS is set up.";
            return false;
        }

        builder = parsed;
        error = null;
        return true;
    }

    public static bool VerifiesServer(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString).SslMode == SslMode.VerifyFull;
}
