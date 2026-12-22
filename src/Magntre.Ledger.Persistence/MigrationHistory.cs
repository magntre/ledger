namespace Magntre.Ledger.Persistence;

internal sealed record MigrationHistory(
    IReadOnlyList<string> Unknown,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> OutOfOrder,
    string? Latest)
{
    public static MigrationHistory Compare(IReadOnlyCollection<string> applied, IReadOnlyCollection<string> compiled)
    {
        var unknown = applied.Except(compiled).ToList();
        var missing = compiled.Except(applied).ToList();
        var latest = applied.Count == 0 ? null : applied.Max(StringComparer.Ordinal);
        var outOfOrder = latest is null
            ? []
            : missing.Where(id => string.CompareOrdinal(id, latest) < 0).ToList();
        return new MigrationHistory(unknown, missing, outOfOrder, latest);
    }

    public static string? Refusal(IReadOnlyCollection<string> applied, IReadOnlyCollection<string> compiled)
    {
        var history = Compare(applied, compiled);
        if (history.Unknown.Count > 0)
        {
            return $"Refusing to migrate: the database holds migrations this build does not contain: {string.Join(", ", history.Unknown)}. Run the build that matches the database. Nothing was changed.";
        }

        return history.OutOfOrder.Count == 0
            ? null
            : $"Refusing to migrate: {string.Join(", ", history.OutOfOrder)} sorts before the applied migration {history.Latest}, so it was added out of order. This is a defect in the build, not in the database: report it, and run the build that matches the database meanwhile. Nothing was changed.";
    }
}
