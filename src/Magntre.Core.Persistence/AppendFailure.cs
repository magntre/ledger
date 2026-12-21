using Npgsql;

namespace Magntre.Core.Persistence;

internal static class AppendFailure
{
    public const string ExternalIdIndex = "ux_entries_external_id";

    public const string AccountKeyIndex = "ux_accounts_external_id";

    public const string AccountLedgerKey = "FK_accounts_ledgers_tenant_id_ledger_id";

    private const string UniqueViolation = "23505";

    private const string ForeignKeyViolation = "23503";

    private const string LockNotAvailable = "55P03";

    public static bool IsExternalIdCollision(Exception exception) =>
        Postgres(exception) is { SqlState: UniqueViolation, ConstraintName: ExternalIdIndex };

    public static bool IsAccountKeyCollision(Exception exception) =>
        Postgres(exception) is { SqlState: UniqueViolation, ConstraintName: AccountKeyIndex };

    public static bool IsMissingLedger(Exception exception) =>
        Postgres(exception) is { SqlState: ForeignKeyViolation, ConstraintName: AccountLedgerKey };

    public static bool IsLockTimeout(Exception exception) =>
        Postgres(exception) is { SqlState: LockNotAvailable };

    private static PostgresException? Postgres(Exception exception) =>
        exception as PostgresException ?? exception.InnerException as PostgresException;
}
