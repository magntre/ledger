using Npgsql;

namespace Magntre.Ledger.Persistence;

internal static class FailureText
{
    public static string Reason(Exception exception)
    {
        var postgres = exception as PostgresException ?? exception.InnerException as PostgresException;
        return postgres is null
            ? Chain(exception)
            : $"{postgres.SqlState} {postgres.MessageText}";
    }

    private static string Chain(Exception exception) =>
        string.Join(": ", Walk(exception).Select(next => next.Message.TrimEnd('.')).Distinct());

    private static IEnumerable<Exception> Walk(Exception exception)
    {
        for (var next = exception; next is not null; next = next.InnerException)
        {
            yield return next;
        }
    }
}
