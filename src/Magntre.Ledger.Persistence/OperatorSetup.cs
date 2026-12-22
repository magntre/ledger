namespace Magntre.Ledger.Persistence;

public static class OperatorSetup
{
    public static IReadOnlyList<string> Roles { get; } = [RoleJudgement.MigratorRole, RoleJudgement.ServerRole];

    public static string CreateRole(string role) => $"CREATE ROLE {role} LOGIN";

    public static string CreateDatabase(string database) =>
        $"CREATE DATABASE \"{database.Replace("\"", "\"\"", StringComparison.Ordinal)}\" TEMPLATE template0 OWNER {RoleJudgement.MigratorRole}";

    public static IReadOnlyList<string> Statements(string database) =>
    [
        .. Roles.Select(CreateRole),
        CreateDatabase(database),
    ];
}
