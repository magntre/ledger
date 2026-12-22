using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public sealed class SupportedVersionTests(TestCluster cluster)
{
    [Fact]
    public async Task The_cluster_the_tests_run_on_is_the_supported_major_version()
    {
        await cluster.EnsureReadyAsync();
        await using var connection = new NpgsqlConnection(cluster.ConnectionString("postgres"));
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        Assert.Equal(LedgerDbContext.SupportedPostgresMajor, connection.PostgreSqlVersion.Major);
    }
}
