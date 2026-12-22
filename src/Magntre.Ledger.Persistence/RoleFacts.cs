namespace Magntre.Ledger.Persistence;

internal sealed record RoleRow(string Name, bool Superuser, bool BypassRowLevelSecurity, bool CreateRole, bool Replication);

internal sealed record RoleFacts(
    string SessionUser,
    string CurrentUser,
    bool ServerRoleIsMemberOfCurrentUser,
    IReadOnlyList<RoleRow> Memberships,
    IReadOnlyList<string> Owned);
