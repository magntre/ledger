using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public sealed class MigrationFailureTextTests
{
    private static readonly MigrationRequest Request = new("Host=db", TimeSpan.FromSeconds(90));

    [Fact]
    public void The_cause_inside_a_connection_failure_is_reported()
    {
        var exception = new NpgsqlException(
            "Failed to connect to 10.0.0.5:5432.",
            new IOException("Connection refused."));

        var text = SchemaMigrator.Describe(exception, "connecting", null, [], Request);

        Assert.Equal(
            "Failed while connecting: Failed to connect to 10.0.0.5:5432: Connection refused. Nothing was changed. Fix the cause and run migrate again. Lock timeout 5 s, statement timeout 90 s.",
            text);
    }

    [Fact]
    public void A_repeated_message_is_reported_once()
    {
        var exception = new InvalidOperationException("same", new InvalidOperationException("same"));

        Assert.Contains("Failed while connecting: same.", SchemaMigrator.Describe(exception, "connecting", null, [], Request), StringComparison.Ordinal);
    }

    [Fact]
    public void The_pending_migrations_are_listed()
    {
        var text = SchemaMigrator.Describe(new InvalidOperationException("boom"), "applying migration 002_b", "002_b", ["002_b", "003_c"], Request);

        Assert.Contains("Still pending: 002_b, 003_c.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_interrupt_before_any_migration_reports_that_nothing_changed()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        var result = await SchemaMigrator.MigrateAsync(
            new MigrationRequest("Host=unused;SSL Mode=Disable", TimeSpan.FromSeconds(90)),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            source.Token);

        Assert.Equal(MigrationOutcome.Failed, result.Outcome);
        Assert.Contains("Cancelled while connecting", result.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failure_while_applying_says_the_migration_is_rolled_back_as_a_whole_and_to_run_again()
    {
        var text = SchemaMigrator.Describe(new InvalidOperationException("boom"), "applying migration 002_b", "002_b", ["002_b"], Request);

        Assert.Contains("rolled back as a whole", text, StringComparison.Ordinal);
        Assert.Contains("run migrate again", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_interrupt_while_applying_says_the_migration_is_rolled_back_as_a_whole_and_lists_what_is_pending()
    {
        var text = SchemaMigrator.Cancelled("applying migration 002_b", "002_b", ["002_b", "003_c"]);

        Assert.Contains("rolled back as a whole", text, StringComparison.Ordinal);
        Assert.Contains("Run migrate again to continue", text, StringComparison.Ordinal);
        Assert.Contains("Still pending: 002_b, 003_c.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_client_command_timeout_is_the_statement_timeout_plus_a_grace_period() =>
        Assert.Equal(TimeSpan.FromSeconds(120), SchemaMigrator.ClientCommandTimeout(new MigrationRequest("Host=db", TimeSpan.FromSeconds(90))));

    [Fact]
    public void The_session_connection_is_unpooled_named_and_keeps_both_ends_alive()
    {
        var builder = new NpgsqlConnectionStringBuilder(SchemaMigrator.SessionConnectionString(Request));

        Assert.False(builder.Pooling);
        Assert.True(builder.TcpKeepAlive);
        Assert.Equal(30, builder.TcpKeepAliveTime);
        Assert.Equal(10, builder.TcpKeepAliveInterval);
        Assert.Equal("magntre-migrate", builder.ApplicationName);
    }

    [Fact]
    public void The_context_carries_the_client_command_timeout()
    {
        using var connection = new NpgsqlConnection("Host=unused");
        using var context = SchemaMigrator.CreateContext(connection, Request);

        var extension = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions
            .GetService<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions>(context)
            .Extensions.OfType<Microsoft.EntityFrameworkCore.Infrastructure.RelationalOptionsExtension>().Single();
        Assert.Equal(120, extension.CommandTimeout);
    }

    [Fact]
    public void A_statement_timeout_names_the_variable_that_raises_it()
    {
        var timeout = new PostgresException("canceling statement due to statement timeout", "ERROR", "ERROR", "57014");

        var text = SchemaMigrator.Describe(timeout, "applying migration 002_b", "002_b", ["002_b"], Request);

        Assert.Contains(MigrationRequest.StatementTimeoutVariable, text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lock_timeout_says_it_is_fixed_and_who_to_look_for()
    {
        var timeout = new PostgresException("canceling statement due to lock timeout", "ERROR", "ERROR", "55P03");

        var text = SchemaMigrator.Describe(timeout, "applying migration 002_b", "002_b", ["002_b"], Request);

        Assert.Contains("lock timeout is fixed", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("28P01", "PGPASSFILE")]
    [InlineData("3D000", "database does not exist")]
    public void A_connection_failure_with_a_known_cause_says_what_to_check(string sqlState, string advice)
    {
        var failure = new PostgresException("rejected", "FATAL", "FATAL", sqlState);

        var text = SchemaMigrator.Describe(failure, "connecting", null, [], Request);

        Assert.Contains(advice, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unreachable_server_is_reported_as_a_failure_while_connecting_and_nothing_changed()
    {
        var result = await SchemaMigrator.MigrateAsync(
            new MigrationRequest("Host=127.0.0.1;Port=1;SSL Mode=Disable;Timeout=3", TimeSpan.FromSeconds(90)),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            TestContext.Current.CancellationToken);

        Assert.Equal(MigrationOutcome.Failed, result.Outcome);
        Assert.StartsWith("Failed while connecting: ", result.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed", result.Message, StringComparison.Ordinal);
    }
}
