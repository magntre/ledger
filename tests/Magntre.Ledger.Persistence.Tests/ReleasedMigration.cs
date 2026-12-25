using System.Security.Cryptography;
using System.Text;

namespace Magntre.Ledger.Persistence.Tests;

internal sealed record ReleasedMigration(string File, string Hash)
{
    private const string MigrationPrefix = "migrations/";
    private const string Baseline = "released-migrations.sha256";

    public static IReadOnlyList<ReleasedMigration> Read() => Parse(Encoding.UTF8.GetString(Resource(Baseline)));

    public static IReadOnlyList<ReleasedMigration> Parse(string baseline) =>
        baseline
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split("  ", 2))
            .Select(parts => new ReleasedMigration(parts[1], parts[0]))
            .ToList();

    public static IReadOnlyDictionary<string, string> CompiledFiles() =>
        typeof(ReleasedMigration).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(MigrationPrefix, StringComparison.Ordinal))
            .ToDictionary(name => name[MigrationPrefix.Length..], name => HashOf(Resource(name)), StringComparer.Ordinal);

    public static string HashOf(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    public static string? LastMigration(IReadOnlyList<ReleasedMigration> released) =>
        released.Select(migration => migration.File.Split('.')[0]).Order(StringComparer.Ordinal).LastOrDefault();

    public static IReadOnlyList<string> Differences(
        IReadOnlyList<ReleasedMigration> released,
        IReadOnlyDictionary<string, string> files)
    {
        var last = LastMigration(released);
        var recorded = released.Select(migration => migration.File).ToHashSet(StringComparer.Ordinal);
        return released
            .Where(migration => files.GetValueOrDefault(migration.File) != migration.Hash)
            .Select(migration => files.ContainsKey(migration.File) ? $"{migration.File} was changed" : $"{migration.File} was removed or renamed")
            .Concat(files.Keys
                .Where(file => !recorded.Contains(file) && string.CompareOrdinal(file.Split('.')[0], last) <= 0)
                .Select(file => $"{file} sorts before the last released migration"))
            .ToList();
    }

    private static byte[] Resource(string name)
    {
        using var stream = typeof(ReleasedMigration).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is not embedded in the test assembly.");
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return content.ToArray();
    }
}
