using Npgsql;

namespace Magntre.Ledger.Persistence;

public static class DatabaseFailure
{
    private const string QueryCanceled = "57014";

    public static bool IsTimeLimit(Exception failure)
    {
        for (var cause = failure; cause is not null; cause = cause.InnerException)
        {
            if (cause is PostgresException postgres)
            {
                return postgres.SqlState == QueryCanceled;
            }
        }

        return false;
    }

    public static bool IsUnavailable(Exception failure)
    {
        for (var cause = failure; cause is not null; cause = cause.InnerException)
        {
            switch (cause)
            {
                case PostgresException postgres:
                    return postgres.IsTransient;
                case NpgsqlException or TimeoutException:
                    return true;
            }
        }

        return false;
    }

    public static string Kind(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        var root = failure.GetBaseException();
        return root is PostgresException postgres
            ? $"{nameof(PostgresException)} {postgres.SqlState}"
            : root.GetType().Name;
    }
}
