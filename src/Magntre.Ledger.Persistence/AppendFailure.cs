using System.Globalization;
using System.Text.RegularExpressions;
using Npgsql;

namespace Magntre.Ledger.Persistence;

internal static partial class AppendFailure
{
    public const string EntryKeyIndex = "ux_entries_external_id";

    public const string ReversalIndex = "ux_entries_reverses_entry_id";

    public const string AccountKeyIndex = "ux_accounts_external_id";

    public const string LedgerKeyIndex = "ux_ledgers_external_id";

    public const string AccountLedgerKey = "FK_accounts_ledgers_tenant_id_ledger_id";

    public const string LockLedgerKey = "FK_ledger_locks_ledgers_tenant_id_ledger_id";

    public const string EntryLedgerKey = "FK_entries_ledgers_tenant_id_ledger_id";

    public const string LineAccountKey = "FK_lines_accounts_tenant_id_ledger_id_account_id";

    public const string PeriodIsOpen = "period_is_open";

    public const string AccountNotOverdrawn = "account_not_overdrawn";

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

    public static bool IsMissingEntryLedger(Exception exception) =>
        Postgres(exception) is { SqlState: ForeignKeyViolation, ConstraintName: EntryLedgerKey };

    public static bool IsMissingLineAccount(Exception exception) =>
        Postgres(exception) is { SqlState: ForeignKeyViolation, ConstraintName: LineAccountKey };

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

    public static Overdrawn? OverdrawnAccount(Exception exception)
    {
        if (Postgres(exception) is not { SqlState: CheckViolation, ConstraintName: AccountNotOverdrawn } failure)
        {
            return null;
        }

        var match = OverdrawnMessage().Match(failure.MessageText);
        if (!match.Success
            || !Guid.TryParseExact(match.Groups["account"].Value, "D", out var account)
            || account == Guid.Empty
            || !CurrencyCode.TryParse(match.Groups["currency"].Value, out var currency))
        {
            return null;
        }

        return new Overdrawn(new AccountId(account), currency);
    }

    public static bool IsLockTimeout(Exception exception) =>
        Postgres(exception) is { SqlState: LockNotAvailable };

    public static bool IsStatementTimeout(Exception exception) =>
        Postgres(exception) is { SqlState: QueryCanceled };

    private static PostgresException? Postgres(Exception exception) =>
        exception as PostgresException ?? exception.InnerException as PostgresException;

    [GeneratedRegex(@"\(account (?<account>[0-9a-f-]{36}), currency (?<currency>[^)]+)\)\z", RegexOptions.CultureInvariant)]
    private static partial Regex OverdrawnMessage();
}
