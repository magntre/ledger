using System.Diagnostics.CodeAnalysis;

namespace Magntre.Ledger.Persistence;

public sealed record SchemaLockRequest(string ConnectionString)
{
    public const string ConnectionVariable = "MAGNTRE_SERVER_CONNECTION";

    public bool VerifiesServer => ConnectionSettings.VerifiesServer(ConnectionString);

    public static bool TryParse(
        string? connectionString,
        bool allowInsecure,
        [NotNullWhen(true)] out SchemaLockRequest? request,
        [NotNullWhen(false)] out string? error)
    {
        request = null;
        if (!ConnectionSettings.TryRead(ConnectionVariable, connectionString, allowInsecure, out var builder, out error))
        {
            return false;
        }

        request = new SchemaLockRequest(builder.ConnectionString);
        return true;
    }
}
