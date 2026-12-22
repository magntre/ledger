using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Magntre.Ledger.Persistence;

public sealed record MigrationRequest(string ConnectionString, TimeSpan StatementTimeout)
{
    public const string VariablePrefix = "MAGNTRE_MIGRATOR_";
    public const string ConnectionVariable = VariablePrefix + "CONNECTION";
    public const string StatementTimeoutVariable = VariablePrefix + "STATEMENT_TIMEOUT";

    public const int MaxStatementTimeoutSeconds = 7 * 24 * 60 * 60;

    public static readonly TimeSpan DefaultStatementTimeout = TimeSpan.FromHours(1);

    public bool VerifiesServer => ConnectionSettings.VerifiesServer(ConnectionString);

    public static bool TryParse(
        string? connectionString,
        string? statementTimeoutSeconds,
        bool allowInsecure,
        [NotNullWhen(true)] out MigrationRequest? request,
        [NotNullWhen(false)] out string? error)
    {
        request = null;
        if (!ConnectionSettings.TryRead(ConnectionVariable, connectionString, allowInsecure, out var builder, out error))
        {
            return false;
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
