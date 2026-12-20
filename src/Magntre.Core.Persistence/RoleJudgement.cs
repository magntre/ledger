namespace Magntre.Core.Persistence;

internal static class RoleJudgement
{
    public const string ServerRole = "magntre_server";

    private static readonly string[] PredefinedRolesWithHostAccess =
    [
        "pg_execute_server_program",
        "pg_read_server_files",
        "pg_write_server_files",
    ];

    public static IReadOnlyList<string> Refusals(RoleFacts facts, string serverRole = ServerRole)
    {
        if (facts.SessionUser != facts.CurrentUser)
        {
            return
            [
                $"the session user {facts.SessionUser} differs from the current role {facts.CurrentUser}: connect directly as the migration role, without SET ROLE",
            ];
        }

        var own = facts.Memberships.FirstOrDefault(row => row.Name == facts.CurrentUser);
        if (own is { Superuser: true })
        {
            return [$"role {facts.CurrentUser} is a superuser"];
        }

        var refusals = new List<string>();
        foreach (var row in facts.Memberships)
        {
            var subject = row.Name == facts.CurrentUser
                ? $"role {row.Name}"
                : $"role {facts.CurrentUser} is a member of {row.Name}, which";
            if (row.Superuser)
            {
                refusals.Add($"{subject} is a superuser");
            }

            if (row.BypassRowLevelSecurity)
            {
                refusals.Add($"{subject} bypasses row-level security");
            }

            if (row.CreateRole)
            {
                refusals.Add($"{subject} may create roles");
            }

            if (row.Replication)
            {
                refusals.Add($"{subject} may stream replication, which carries every tenant's rows");
            }

            if (row.Name == serverRole)
            {
                refusals.Add($"{subject} is the server role");
            }

            if (PredefinedRolesWithHostAccess.Contains(row.Name))
            {
                refusals.Add($"role {facts.CurrentUser} has access to the database host's files or programs through {row.Name}");
            }
        }

        if (facts.ServerRoleIsMemberOfCurrentUser)
        {
            refusals.Add($"the server role is a member of {facts.CurrentUser}, so the server could act as it");
        }

        return refusals;
    }
}
