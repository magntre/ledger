using Npgsql;

namespace Magntre.Core.Persistence;

internal static class RoleFactsReader
{
    public static async Task<RoleFacts> ReadAsync(NpgsqlConnection connection, string serverRole, CancellationToken cancellationToken)
    {
        string sessionUser;
        string currentUser;
        bool serverIsMember;
        await using (var command = new NpgsqlCommand(
            """
            SELECT session_user::text, current_user::text,
                EXISTS (
                    SELECT 1 FROM pg_roles server, pg_roles me
                    WHERE server.rolname = @server AND me.rolname = current_user
                        AND pg_has_role(server.oid, me.oid, 'MEMBER'))
            """,
            connection))
        {
            command.Parameters.AddWithValue("server", serverRole);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            sessionUser = reader.GetString(0);
            currentUser = reader.GetString(1);
            serverIsMember = reader.GetBoolean(2);
        }

        var memberships = new List<RoleRow>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT rolname::text, rolsuper, rolbypassrls, rolcreaterole, rolreplication
            FROM pg_roles
            WHERE pg_has_role(current_user, oid, 'MEMBER')
            ORDER BY rolname
            """,
            connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                memberships.Add(new RoleRow(reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4)));
            }
        }

        return new RoleFacts(sessionUser, currentUser, serverIsMember, memberships);
    }
}
