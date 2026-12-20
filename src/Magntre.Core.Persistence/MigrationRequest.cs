using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Npgsql;

namespace Magntre.Core.Persistence;

public sealed record MigrationRequest(string ConnectionString, TimeSpan StatementTimeout)
{
    public const string ConnectionVariable = "MAGNTRE_MIGRATOR_CONNECTION";
    public const string StatementTimeoutVariable = "MAGNTRE_MIGRATOR_STATEMENT_TIMEOUT";

    public const int MaxStatementTimeoutSeconds = 7 * 24 * 60 * 60;

    public static readonly TimeSpan DefaultStatementTimeout = TimeSpan.FromHours(1);

    public static bool TryParse(
        string? connectionString,
        string? statementTimeoutSeconds,
        [NotNullWhen(true)] out MigrationRequest? request,
        [NotNullWhen(false)] out string? error)
    {
        request = null;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            error = $"{ConnectionVariable} is not set.";
            return false;
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            error = $"{ConnectionVariable} is not a valid connection string.";
            return false;
        }

        if (!string.IsNullOrEmpty(builder.Password) || !string.IsNullOrEmpty(builder.SslPassword))
        {
            error = $"{ConnectionVariable} must not contain a password or a key passphrase. Pass the password in a password file (PGPASSFILE, or the default pgpass location); keep a certificate's passphrase out of the connection string.";
            return false;
        }

        if (!builder.ShouldSerialize("SSL Mode"))
        {
            builder.SslMode = SslMode.VerifyFull;
        }

        var timeout = DefaultStatementTimeout;
        if (!string.IsNullOrWhiteSpace(statementTimeoutSeconds))
        {
            if (!int.TryParse(statementTimeoutSeconds, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0 || seconds > MaxStatementTimeoutSeconds)
            {
                error = $"{StatementTimeoutVariable} must be a whole number of seconds from 1 to {MaxStatementTimeoutSeconds}.";
                return false;
            }

            timeout = TimeSpan.FromSeconds(seconds);
        }

        request = new MigrationRequest(builder.ConnectionString, timeout);
        error = null;
        return true;
    }
}
