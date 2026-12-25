using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public sealed class ReleaseUpgradeTests(TestCluster cluster)
{
    private static string Journal(Guid tenant, Guid ledger, Guid debited, Guid credited, Guid sale, Guid refund) => $"""
        INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES
            ('{tenant}', '{ledger}', 'books', now(), 'seed');
        INSERT INTO accounts (tenant_id, ledger_id, id, external_id, balance_rule, created_at, created_by) VALUES
            ('{tenant}', '{ledger}', '{debited}', 'debited', 1, now(), 'seed'), ('{tenant}', '{ledger}', '{credited}', 'credited', 1, now(), 'seed');
        INSERT INTO ledger_locks (tenant_id, ledger_id, through_date, created_at, created_by) VALUES
            ('{tenant}', '{ledger}', '2026-12-01', now(), 'seed');
        INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by) VALUES
            ('{tenant}', '{ledger}', '{sale}', 'sale', '2026-12-19', now(), 'seed');
        INSERT INTO lines (tenant_id, ledger_id, entry_id, position, account_id, amount, currency, side) VALUES
            ('{tenant}', '{ledger}', '{sale}', 0, '{debited}', 170141183460469231731687303715884105727, 'USD', 1),
            ('{tenant}', '{ledger}', '{sale}', 1, '{credited}', 170141183460469231731687303715884105727, 'USD', 2);
        INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by, reverses_entry_id) VALUES
            ('{tenant}', '{ledger}', '{refund}', 'refund', '2026-12-20', now(), 'seed', '{sale}');
        INSERT INTO lines (tenant_id, ledger_id, entry_id, position, account_id, amount, currency, side) VALUES
            ('{tenant}', '{ledger}', '{refund}', 0, '{debited}', 170141183460469231731687303715884105727, 'USD', 2),
            ('{tenant}', '{ledger}', '{refund}', 1, '{credited}', 170141183460469231731687303715884105727, 'USD', 1);
        """;

    [Fact]
    public async Task AnUpgradeFromTheLastRelease_KeepsTheJournalAndTheSchema()
    {
        var released = ReleasedMigration.LastMigration(ReleasedMigration.Read());
        Assert.SkipWhen(released is null, "No release has recorded its migrations.");
        var cancel = TestContext.Current.CancellationToken;
        var name = await cluster.CreateEmptyDatabaseAsync(cancel);
        try
        {
            await MigrateAsync(name, released, cancel);
            await using var connection = new NpgsqlConnection(
                new NpgsqlConnectionStringBuilder(cluster.ConnectionString(name)) { Pooling = false }.ConnectionString);
            await connection.OpenAsync(cancel);
            await using (var insert = new NpgsqlCommand(
                Journal(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
                connection))
            {
                await insert.ExecuteNonQueryAsync(cancel);
            }

            var schema = await SchemaFact.ReadAsync(connection, cancel);
            var reads = schema
                .Where(fact => fact.Kind == SchemaFact.ColumnKind)
                .GroupBy(fact => fact.Table)
                .Select(table => $"SELECT ROW({string.Join(", ", table.Select(column => $"\"{column.Name}\""))})::text FROM \"{table.Key}\" ORDER BY 1")
                .ToList();
            var rows = await RowsAsync(connection, reads, cancel);
            Assert.All(
                ["ledgers", "accounts", "ledger_locks", "entries", "lines"],
                table => Assert.Contains(rows, row => row.Contains($"FROM \"{table}\"", StringComparison.Ordinal)));

            await MigrateAsync(name, null, cancel);

            Assert.Empty(SchemaFact.Broken(schema, await SchemaFact.ReadAsync(connection, cancel)));
            var kept = await RowsAsync(connection, reads, cancel);
            Assert.All(rows, row => Assert.Contains(row, kept));
        }
        finally
        {
            await cluster.DropDatabaseAsync(name);
        }
    }

    private async Task MigrateAsync(string database, string? target, CancellationToken cancellationToken)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(cluster.ConnectionString(database, TestCluster.MigratorRole)) { Pooling = false };
        await using var context = new LedgerDbContext(LedgerDbContext.CreateOptions(connectionString.ConnectionString), tenant: null);
        await context.GetService<IMigrator>().MigrateAsync(target, cancellationToken);
    }

    private static async Task<List<string>> RowsAsync(NpgsqlConnection connection, List<string> reads, CancellationToken cancellationToken)
    {
        var rows = new List<string>();
        foreach (var read in reads)
        {
            await using var command = new NpgsqlCommand(read, connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add($"{read}: {reader.GetString(0)}");
            }
        }

        return rows;
    }
}
