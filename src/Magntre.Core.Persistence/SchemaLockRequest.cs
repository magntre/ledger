using System.Diagnostics.CodeAnalysis;

namespace Magntre.Core.Persistence;

public sealed record SchemaLockRequest(string ConnectionString)
{
    public const string ConnectionVariable = "MAGNTRE_SERVER_CONNECTION";

    public static bool TryParse(
        string? connectionString,
        [NotNullWhen(true)] out SchemaLockRequest? request,
        [NotNullWhen(false)] out string? error)
    {
        request = null;
        if (!ConnectionSettings.TryRead(ConnectionVariable, connectionString, out var builder, out error))
        {
            return false;
        }

        request = new SchemaLockRequest(builder.ConnectionString);
        return true;
    }
}
