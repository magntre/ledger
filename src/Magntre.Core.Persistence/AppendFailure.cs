using System.Globalization;
using Npgsql;

namespace Magntre.Core.Persistence;

internal static class AppendFailure
{
    public const string EntryKeyIndex = "ux_entries_external_id";

    public const string AccountKeyIndex = "ux_accounts_external_id";

    public const string LedgerKeyIndex = "ux_ledgers_external_id";

    public const string AccountLedgerKey = "FK_accounts_ledgers_tenant_id_ledger_id";

    public const string LockLedgerKey = "FK_ledger_locks_ledgers_tenant_id_ledger_id";

    public const string PeriodIsOpen = "period_is_open";

    private const string LockedThroughMarker = "locked through ";

    private const string UniqueViolation = "23505";

    private const string ForeignKeyViolation = "23503";

    private const string CheckViolation = "23514";

    private const string LockNotAvailable = "55P03";

    private const string QueryCanceled = "57014";

    public static bool IsCollisionOn(Exception exception, string index) =>
        Postgres(exception) is { SqlState: UniqueViolation } failure && failure.ConstraintName == index;

    public static bool IsMissingLedger(Exception exception) =>
        Postgres(exception) is { SqlState: ForeignKeyViolation, ConstraintName: AccountLedgerKey };

    public static bool IsMissingLockLedger(Exception exception) =>
        Postgres(exception) is { SqlState: ForeignKeyViolation, ConstraintName: LockLedgerKey };

    public static DateOnly? LockedThrough(Exception exception)
    {
        if (Postgres(exception) is not { SqlState: CheckViolation, ConstraintName: PeriodIsOpen } failure)
        {
            return null;
        }

        var start = failure.MessageText.LastIndexOf(LockedThroughMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var text = failure.MessageText[(start + LockedThroughMarker.Length)..].TrimEnd('.');
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var through) ? through : null;
    }

    public static bool IsLockTimeout(Exception exception) =>
        Postgres(exception) is { SqlState: LockNotAvailable };

    public static bool IsStatementTimeout(Exception exception) =>
        Postgres(exception) is { SqlState: QueryCanceled };

    private static PostgresException? Postgres(Exception exception) =>
        exception as PostgresException ?? exception.InnerException as PostgresException;
}
