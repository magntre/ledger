using System.Diagnostics.CodeAnalysis;
using Npgsql;

namespace Magntre.Core.Persistence;

internal static class ConnectionSettings
{
    public static bool TryRead(
        string variable,
        string? connectionString,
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

        builder = parsed;
        error = null;
        return true;
    }
}
