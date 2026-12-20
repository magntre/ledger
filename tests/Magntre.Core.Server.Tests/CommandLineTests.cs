using Magntre.Core.Persistence;

namespace Magntre.Core.Server.Tests;

public sealed class CommandLineTests
{
    private const string Connection = "Host=db;Database=core;Username=magntre_migrator";

    private static Func<string, string?> Environment(string? connection = Connection, string? timeout = null) =>
        name => name switch
        {
            MigrationRequest.ConnectionVariable => connection,
            MigrationRequest.StatementTimeoutVariable => timeout,
            _ => null,
        };

    private static Func<MigrationRequest, CancellationToken, Task<MigrationResult>> Returning(
        MigrationOutcome outcome,
        string message = "message",
        Action<MigrationRequest>? seen = null) =>
        (request, _) =>
        {
            seen?.Invoke(request);
            return Task.FromResult(new MigrationResult(outcome, message));
        };

    private static async Task<(int Code, string Output)> RunAsync(
        string[] args,
        Func<string, string?> environment,
        Func<MigrationRequest, CancellationToken, Task<MigrationResult>> migrate)
    {
        var error = new StringWriter();
        var code = await CommandLine.RunAsync(args, environment, error, migrate, TestContext.Current.CancellationToken);
        return (code, error.ToString());
    }

    [Theory]
    [InlineData(MigrationOutcome.Done, 0)]
    [InlineData(MigrationOutcome.Failed, 1)]
    [InlineData(MigrationOutcome.Refused, 3)]
    [InlineData(MigrationOutcome.Busy, 4)]
    public async Task Each_outcome_has_its_exit_code(MigrationOutcome outcome, int expected)
    {
        var (code, _) = await RunAsync(["migrate"], Environment(), Returning(outcome));

        Assert.Equal(expected, code);
    }

    [Fact]
    public async Task Every_outcome_has_an_exit_code()
    {
        foreach (var outcome in Enum.GetValues<MigrationOutcome>())
        {
            var (code, _) = await RunAsync(["migrate"], Environment(), Returning(outcome));

            Assert.InRange(code, 0, 4);
        }
    }

    [Fact]
    public async Task A_success_prints_nothing_to_the_error_stream()
    {
        var (_, output) = await RunAsync(["migrate"], Environment(), Returning(MigrationOutcome.Done));

        Assert.Equal("", output);
    }

    [Theory]
    [InlineData(MigrationOutcome.Failed)]
    [InlineData(MigrationOutcome.Refused)]
    [InlineData(MigrationOutcome.Busy)]
    public async Task A_stop_prints_its_message(MigrationOutcome outcome)
    {
        var (_, output) = await RunAsync(["migrate"], Environment(), Returning(outcome, "the reason"));

        Assert.Contains("the reason", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("serve")]
    [InlineData("migrate", "extra")]
    public async Task Other_arguments_print_usage_and_never_run_the_migration(params string[] args)
    {
        var ran = false;

        var (code, output) = await RunAsync(args, Environment(), Returning(MigrationOutcome.Done, seen: _ => ran = true));

        Assert.Equal(2, code);
        Assert.Contains("usage: Magntre.Core.Server migrate", output, StringComparison.Ordinal);
        Assert.Contains(MigrationRequest.ConnectionVariable, output, StringComparison.Ordinal);
        Assert.Contains(MigrationRequest.StatementTimeoutVariable, output, StringComparison.Ordinal);
        Assert.Contains("exit codes:", output, StringComparison.Ordinal);
        foreach (var row in new[] { "0  done", "1  failed", "2  bad usage", "3  refused", "4  another migrate" })
        {
            Assert.Contains(row, output, StringComparison.Ordinal);
        }
        Assert.False(ran);
    }

    [Fact]
    public async Task Usage_never_echoes_an_argument()
    {
        var (_, output) = await RunAsync(
            ["Host=db;Password=sentinel-secret"],
            Environment(),
            Returning(MigrationOutcome.Done));

        Assert.DoesNotContain("sentinel-secret", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_connection_is_a_usage_error()
    {
        var (code, output) = await RunAsync(["migrate"], Environment(connection: null), Returning(MigrationOutcome.Done));

        Assert.Equal(2, code);
        Assert.Contains(MigrationRequest.ConnectionVariable, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_in_the_connection_is_refused_and_never_printed()
    {
        var ran = false;

        var (code, output) = await RunAsync(
            ["migrate"],
            Environment(connection: Connection + ";Password=sentinel-secret"),
            Returning(MigrationOutcome.Done, seen: _ => ran = true));

        Assert.Equal(2, code);
        Assert.Contains("password file", output, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel-secret", output, StringComparison.Ordinal);
        Assert.False(ran);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("an hour")]
    public async Task A_bad_statement_timeout_is_a_usage_error_and_never_runs_the_migration(string timeout)
    {
        var ran = false;

        var (code, output) = await RunAsync(
            ["migrate"],
            Environment(timeout: timeout),
            Returning(MigrationOutcome.Done, seen: _ => ran = true));

        Assert.Equal(2, code);
        Assert.Contains(MigrationRequest.StatementTimeoutVariable, output, StringComparison.Ordinal);
        Assert.False(ran);
    }

    [Fact]
    public async Task A_bad_statement_timeout_is_not_repeated_in_the_error()
    {
        var (code, output) = await RunAsync(
            ["migrate"],
            Environment(timeout: "sentinel-timeout"),
            Returning(MigrationOutcome.Done));

        Assert.Equal(2, code);
        Assert.DoesNotContain("sentinel-timeout", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_statement_timeout_reaches_the_migration()
    {
        MigrationRequest? seen = null;

        await RunAsync(["migrate"], Environment(timeout: "90"), Returning(MigrationOutcome.Done, seen: request => seen = request));

        Assert.Equal(TimeSpan.FromSeconds(90), seen!.StatementTimeout);
    }

    [Fact]
    public async Task The_cancellation_token_reaches_the_migration()
    {
        using var source = new CancellationTokenSource();
        CancellationToken received = default;

        await CommandLine.RunAsync(
            ["migrate"],
            Environment(),
            new StringWriter(),
            (_, token) =>
            {
                received = token;
                return Task.FromResult(new MigrationResult(MigrationOutcome.Done, ""));
            },
            source.Token);

        Assert.Equal(source.Token, received);
    }
}
