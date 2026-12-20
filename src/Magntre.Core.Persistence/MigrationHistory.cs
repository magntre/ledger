namespace Magntre.Core.Persistence;

internal static class MigrationHistory
{
    public static string? Refusal(
        IReadOnlyCollection<string> applied,
        IReadOnlyCollection<string> compiled,
        IReadOnlyCollection<string> pending)
    {
        var unknown = applied.Where(id => !compiled.Contains(id)).ToList();
        if (unknown.Count > 0)
        {
            return $"Refusing to migrate: the database holds migrations this build does not contain: {string.Join(", ", unknown)}. Run the build that matches the database. Nothing was changed.";
        }

        if (applied.Count == 0)
        {
            return null;
        }

        var latest = applied.Max(StringComparer.Ordinal)!;
        var behind = pending.Where(id => string.CompareOrdinal(id, latest) < 0).ToList();
        return behind.Count == 0
            ? null
            : $"Refusing to migrate: {string.Join(", ", behind)} sorts before the applied migration {latest}, so it was added out of order. This is a defect in the build, not in the database: report it, and run the build that matches the database meanwhile. Nothing was changed.";
    }
}
