using Microsoft.EntityFrameworkCore;
using Npgsql;

[assembly: AssemblyFixture(typeof(Magntre.Ledger.Persistence.Tests.TestCluster))]

namespace Magntre.Ledger.Persistence.Tests;

public sealed class TestCluster : IAsyncDisposable
{
    public const string MigratorRole = RoleJudgement.MigratorRole;
    public const string ServerRole = RoleJudgement.ServerRole;
    private const string ConnectionVariable = "MAGNTRE_TEST_DATABASE";

    private readonly string template = $"magntre_template_{Guid.NewGuid():N}";
    private readonly SemaphoreSlim cloning = new(1);
    private readonly Lazy<Task> prepared;
    private NpgsqlConnectionStringBuilder admin = new();

    public TestCluster() => prepared = new Lazy<Task>(PrepareAsync);

    public Task EnsureReadyAsync() => prepared.Value;

    public async ValueTask DisposeAsync()
    {
        if (prepared.IsValueCreated && prepared.Value.IsCompletedSuccessfully)
        {
            await ExecuteAsync($"DROP DATABASE IF EXISTS \"{template}\" WITH (FORCE)", CancellationToken.None);
        }

        cloning.Dispose();
    }

    public string ConnectionString(string database, string? role = null) =>
        new NpgsqlConnectionStringBuilder(admin.ConnectionString)
        {
            Database = database,
            Username = role ?? admin.Username,
        }.ConnectionString;

    public async Task<string> CreateDatabaseAsync(CancellationToken cancellationToken)
    {
        await EnsureReadyAsync();
        var name = $"magntre_test_{Guid.NewGuid():N}";
        await cloning.WaitAsync(cancellationToken);
        try
        {
            await ExecuteAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{template}\" OWNER {MigratorRole}", cancellationToken);
        }
        finally
        {
            cloning.Release();
        }

        return name;
    }

    public async Task<string> CreateEmptyDatabaseAsync(CancellationToken cancellationToken)
    {
        await EnsureReadyAsync();
        var name = $"magntre_test_{Guid.NewGuid():N}";
        await ExecuteAsync(OperatorSetup.CreateDatabase(name), cancellationToken);
        return name;
    }

    public Task DropDatabaseAsync(string name) =>
        ExecuteAsync($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", CancellationToken.None);

    private async Task PrepareAsync()
    {
        var cancel = TestContext.Current.CancellationToken;
        var connectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
        Assert.False(
            string.IsNullOrWhiteSpace(connectionString),
            $"{ConnectionVariable} is not set. Run the database tests with ./dev dotnet-db.");
        admin = new NpgsqlConnectionStringBuilder(connectionString);
        foreach (var role in OperatorSetup.Roles)
        {
            await ExecuteAsync($"""
                DO $$ BEGIN
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{role}') THEN
                        {OperatorSetup.CreateRole(role)};
                    END IF;
                EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
                END $$
                """, cancel);
        }

        await ExecuteAsync(OperatorSetup.CreateDatabase(template), cancel);
        await using var context = new LedgerDbContext(
            LedgerDbContext.CreateOptions(
                new NpgsqlConnectionStringBuilder(ConnectionString(template, MigratorRole)) { Pooling = false }.ConnectionString),
            tenant: null);
        await context.Database.MigrateAsync(cancel);
    }

    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(ConnectionString("postgres"));
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
