namespace Magntre.Ledger.Persistence;

internal static class RoleJudgement
{
    public const string ServerRole = "magntre_server";
    public const string MigratorRole = "magntre_migrator";

    private static readonly string[] PredefinedRolesWithHostAccess =
    [
        "pg_execute_server_program",
        "pg_read_server_files",
        "pg_write_server_files",
    ];

    public static IReadOnlyList<string> Refusals(RoleFacts facts, string serverRole = ServerRole)
    {
        var early = Early(facts, "the migration role");
        if (early is not null)
        {
            return early;
        }

        var refusals = Memberships(facts, serverRole, "the server role");
        if (facts.ServerRoleIsMemberOfCurrentUser)
        {
            refusals.Add($"the server role is a member of {facts.CurrentUser}, so the server could act as it");
        }

        return refusals;
    }

    public static IReadOnlyList<string> ServerRefusals(RoleFacts facts)
    {
        var early = Early(facts, "the server role");
        if (early is not null)
        {
            return early;
        }

        var refusals = Memberships(facts, MigratorRole, "the migration role");
        if (facts.Owned.Count > 0)
        {
            refusals.Add($"role {facts.CurrentUser} owns, or through the roles it is a member of inherits ownership of, {string.Join(", ", facts.Owned)}, and the server must own nothing");
        }

        return refusals;
    }

    private static List<string>? Early(RoleFacts facts, string connectAs)
    {
        if (facts.SessionUser != facts.CurrentUser)
        {
            return
            [
                $"the session user {facts.SessionUser} differs from the current role {facts.CurrentUser}: connect directly as {connectAs}, without SET ROLE",
            ];
        }

        var own = facts.Memberships.FirstOrDefault(row => row.Name == facts.CurrentUser);
        return own is { Superuser: true } ? [$"role {facts.CurrentUser} is a superuser"] : null;
    }

    private static List<string> Memberships(RoleFacts facts, string forbiddenRole, string forbiddenLabel)
    {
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

            if (row.Name == forbiddenRole)
            {
                refusals.Add($"{subject} is {forbiddenLabel}");
            }

            if (PredefinedRolesWithHostAccess.Contains(row.Name))
            {
                refusals.Add($"role {facts.CurrentUser} has access to the database host's files or programs through {row.Name}");
            }
        }

        return refusals;
    }
}
