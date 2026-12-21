using Npgsql;

namespace Magntre.Core.Persistence;

internal static class AppendFailure
{
    public const string ExternalIdIndex = "ux_entries_external_id";

    private const string UniqueViolation = "23505";

    private const string LockNotAvailable = "55P03";

    public static bool IsExternalIdCollision(Exception exception) =>
        Postgres(exception) is { SqlState: UniqueViolation, ConstraintName: ExternalIdIndex };

    public static bool IsLockTimeout(Exception exception) =>
        Postgres(exception) is { SqlState: LockNotAvailable };

    private static PostgresException? Postgres(Exception exception) =>
        exception as PostgresException ?? exception.InnerException as PostgresException;
}
