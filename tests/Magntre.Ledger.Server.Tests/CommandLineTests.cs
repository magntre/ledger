using Magntre.Ledger.Persistence;

namespace Magntre.Ledger.Server.Tests;

public sealed class CommandLineTests
{
    private const string Connection = "Host=db;Database=ledger;Username=magntre_migrator";

    private static Dictionary<string, string?> Environment(string? connection = Connection, string? timeout = null) =>
        new()
        {
            [MigrationRequest.ConnectionVariable] = connection,
            [MigrationRequest.StatementTimeoutVariable] = timeout,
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

    private static readonly Func<SchemaLockRequest, CancellationToken, Task<SchemaLockResult>> NoCheck =
        (_, _) => throw new InvalidOperationException("check must not run");

    private static readonly Func<ServeSettings, CancellationToken, Task<int>> NoServe =
        (_, _) => throw new InvalidOperationException("serve must not run");

    private static readonly Func<StatusRequest, CancellationToken, Task<StatusResult>> NoStatus =
        (_, _) => throw new InvalidOperationException("status must not run");

    private static async Task<(int Code, string Output)> RunAsync(
        string[] args,
        IReadOnlyDictionary<string, string?> environment,
        Func<MigrationRequest, CancellationToken, Task<MigrationResult>> migrate,
        Func<SchemaLockRequest, CancellationToken, Task<SchemaLockResult>>? check = null)
    {
        var error = new StringWriter();
        var code = await CommandLine.RunAsync(args, environment, null, new StringWriter(), error, migrate, check ?? NoCheck, NoServe, NoStatus, TestContext.Current.CancellationToken);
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
    [InlineData("start")]
    [InlineData("migrate", "extra")]
    public async Task Other_arguments_print_usage_and_never_run_the_migration(params string[] args)
    {
        var ran = false;

        var (code, output) = await RunAsync(args, Environment(), Returning(MigrationOutcome.Done, seen: _ => ran = true));

        Assert.Equal(2, code);
        Assert.Contains("usage: Magntre.Ledger.Server serve", output, StringComparison.Ordinal);
        Assert.Contains("Magntre.Ledger.Server migrate", output, StringComparison.Ordinal);
        Assert.Contains("Magntre.Ledger.Server check", output, StringComparison.Ordinal);
        Assert.Contains("--help", output, StringComparison.Ordinal);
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
            null,
            new StringWriter(),
            new StringWriter(),
            (_, token) =>
            {
                received = token;
                return Task.FromResult(new MigrationResult(MigrationOutcome.Done, ""));
            },
            NoCheck,
            NoServe,
            NoStatus,
            source.Token);

        Assert.Equal(source.Token, received);
    }

    private const string ServerConnection = "Host=db;Database=ledger;Username=magntre_server";

    private static Dictionary<string, string?> ServerEnvironment(string? connection = ServerConnection, params (string Name, string? Value)[] extra)
    {
        var environment = new Dictionary<string, string?> { [SchemaLockRequest.ConnectionVariable] = connection };
        foreach (var (name, value) in extra)
        {
            environment[name] = value;
        }

        return environment;
    }

    private static Func<SchemaLockRequest, CancellationToken, Task<SchemaLockResult>> Checking(
        SchemaLockOutcome outcome,
        string message = "message",
        Action<SchemaLockRequest>? seen = null) =>
        (request, _) =>
        {
            seen?.Invoke(request);
            return Task.FromResult(new SchemaLockResult(outcome, message));
        };

    private static Func<MigrationRequest, CancellationToken, Task<MigrationResult>> NoMigration { get; } =
        (_, _) => throw new InvalidOperationException("migrate must not run");

    [Theory]
    [InlineData(SchemaLockOutcome.Passed, 0)]
    [InlineData(SchemaLockOutcome.Refused, 3)]
    [InlineData(SchemaLockOutcome.Failed, 5)]
    public async Task Each_check_outcome_has_its_exit_code(SchemaLockOutcome outcome, int expected)
    {
        var (code, _) = await RunAsync(["check"], ServerEnvironment(), NoMigration, Checking(outcome));

        Assert.Equal(expected, code);
    }

    [Fact]
    public async Task Every_check_outcome_has_an_exit_code()
    {
        foreach (var outcome in Enum.GetValues<SchemaLockOutcome>())
        {
            var (code, _) = await RunAsync(["check"], ServerEnvironment(), NoMigration, Checking(outcome));

            Assert.True(code is 0 or 3 or 5);
        }
    }

    [Fact]
    public async Task A_passing_check_prints_nothing_to_the_error_stream()
    {
        var (_, output) = await RunAsync(["check"], ServerEnvironment(), NoMigration, Checking(SchemaLockOutcome.Passed));

        Assert.Equal("", output);
    }

    [Theory]
    [InlineData(SchemaLockOutcome.Refused)]
    [InlineData(SchemaLockOutcome.Failed)]
    public async Task A_check_that_stops_prints_its_message(SchemaLockOutcome outcome)
    {
        var (_, output) = await RunAsync(["check"], ServerEnvironment(), NoMigration, Checking(outcome, "the reason"));

        Assert.Contains("the reason", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MAGNTRE_MIGRATOR_CONNECTION")]
    [InlineData("MAGNTRE_MIGRATOR_STATEMENT_TIMEOUT")]
    [InlineData("MAGNTRE_MIGRATOR_SOMETHING_NEW")]
    public async Task A_migration_variable_in_the_environment_refuses_the_check_before_it_runs(string name)
    {
        var (code, output) = await RunAsync(
            ["check"],
            ServerEnvironment(ServerConnection, (name, "sentinel-secret")),
            NoMigration);

        Assert.Equal(3, code);
        Assert.StartsWith("refused (environment):", output, StringComparison.Ordinal);
        Assert.Contains(name, output, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel-secret", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task An_empty_migration_variable_does_not_refuse_the_check(string? value)
    {
        var (code, _) = await RunAsync(
            ["check"],
            ServerEnvironment(ServerConnection, ("MAGNTRE_MIGRATOR_CONNECTION", value)),
            NoMigration,
            Checking(SchemaLockOutcome.Passed));

        Assert.Equal(0, code);
    }

    [Fact]
    public async Task A_variable_that_only_looks_similar_does_not_refuse_the_check()
    {
        var (code, _) = await RunAsync(
            ["check"],
            ServerEnvironment(ServerConnection, ("MAGNTRE_MIGRATORS", "x"), ("OTHER_MAGNTRE_MIGRATOR_CONNECTION", "x")),
            NoMigration,
            Checking(SchemaLockOutcome.Passed));

        Assert.Equal(0, code);
    }

    [Fact]
    public async Task A_missing_server_connection_is_a_usage_error()
    {
        var (code, output) = await RunAsync(["check"], ServerEnvironment(connection: null), NoMigration);

        Assert.Equal(2, code);
        Assert.Contains(SchemaLockRequest.ConnectionVariable, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_in_the_server_connection_is_refused_and_never_printed()
    {
        var (code, output) = await RunAsync(
            ["check"],
            ServerEnvironment(ServerConnection + ";Password=sentinel-secret"),
            NoMigration);

        Assert.Equal(2, code);
        Assert.DoesNotContain("sentinel-secret", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_server_connection_reaches_the_check_with_certificate_verification_by_default()
    {
        SchemaLockRequest? seen = null;

        await RunAsync(["check"], ServerEnvironment(), NoMigration, Checking(SchemaLockOutcome.Passed, seen: request => seen = request));

        Assert.Contains("SSL Mode=VerifyFull", seen!.ConnectionString, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("migrate")]
    [InlineData("check")]
    [InlineData("status")]
    public async Task A_failed_tls_load_refuses_the_command_before_it_runs(string command)
    {
        var environment = command == "migrate" ? Environment() : ServerEnvironment();
        var error = new StringWriter();

        var code = await CommandLine.RunAsync([command], environment, "the refusal", new StringWriter(), error, NoMigration, NoCheck, NoServe, NoStatus, TestContext.Current.CancellationToken);

        Assert.Equal(3, code);
        Assert.Equal("the refusal" + System.Environment.NewLine, error.ToString());
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("migrate", "--help")]
    [InlineData("check", "--help")]
    public async Task A_failed_tls_load_leaves_help_working(params string[] args)
    {
        var error = new StringWriter();

        var code = await CommandLine.RunAsync(args, ServerEnvironment(), "the refusal", new StringWriter(), error, NoMigration, NoCheck, NoServe, NoStatus, TestContext.Current.CancellationToken);

        Assert.Equal(0, code);
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public async Task The_migrate_command_never_runs_the_check()
    {
        var (code, _) = await RunAsync(["migrate"], Environment(), Returning(MigrationOutcome.Done));

        Assert.Equal(0, code);
    }

    private const string WeakMigration = Connection + ";SSL Mode=Disable";

    private const string WeakServer = ServerConnection + ";SSL Mode=Disable";

    private static Dictionary<string, string?> With(Dictionary<string, string?> environment, string? hatch)
    {
        environment[InsecureOverride.Variable] = hatch;
        return environment;
    }

    private static Func<MigrationRequest, CancellationToken, Task<MigrationResult>> MustNotMigrate { get; } =
        Returning(MigrationOutcome.Done, seen: _ => throw new InvalidOperationException("migrate must not run"));

    [Fact]
    public async Task A_weak_migration_connection_is_a_usage_error_that_never_reaches_the_migration()
    {
        var (code, output) = await RunAsync(["migrate"], Environment(WeakMigration), MustNotMigrate);

        Assert.Equal(2, code);
        Assert.Contains("SSL Mode=Disable", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_weak_server_connection_is_a_usage_error_that_never_reaches_the_check()
    {
        var (code, output) = await RunAsync(["check"], ServerEnvironment(WeakServer), NoMigration);

        Assert.Equal(2, code);
        Assert.Contains("SSL Mode=Disable", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_override_lets_a_weak_migration_connection_through_with_a_warning()
    {
        MigrationRequest? seen = null;

        var (code, output) = await RunAsync(["migrate"], With(Environment(WeakMigration), "1"), Returning(MigrationOutcome.Done, seen: request => seen = request));

        Assert.Equal(0, code);
        Assert.False(seen!.VerifiesServer);
        Assert.Contains(InsecureOverride.Warning, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_override_lets_a_weak_server_connection_through_with_a_warning()
    {
        var (code, output) = await RunAsync(["check"], With(ServerEnvironment(WeakServer), "1"), NoMigration, Checking(SchemaLockOutcome.Passed));

        Assert.Equal(0, code);
        Assert.Contains(InsecureOverride.Warning, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_override_is_silent_when_the_connection_checks_the_server()
    {
        var (_, migrateOutput) = await RunAsync(["migrate"], With(Environment(), "1"), Returning(MigrationOutcome.Done));
        var (_, checkOutput) = await RunAsync(["check"], With(ServerEnvironment(), "1"), NoMigration, Checking(SchemaLockOutcome.Passed));

        Assert.Equal("", migrateOutput);
        Assert.Equal("", checkOutput);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task A_blank_override_is_off(string? hatch)
    {
        var (code, output) = await RunAsync(["check"], With(ServerEnvironment(WeakServer), hatch), NoMigration);

        Assert.Equal(2, code);
        Assert.DoesNotContain(InsecureOverride.Warning, output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("true")]
    [InlineData("yes")]
    [InlineData(" 1")]
    public async Task Any_override_value_but_1_is_refused_even_for_a_connection_that_checks_the_server(string hatch)
    {
        var (migrateCode, migrateOutput) = await RunAsync(["migrate"], With(Environment(), hatch), MustNotMigrate);
        var (checkCode, checkOutput) = await RunAsync(["check"], With(ServerEnvironment(), hatch), NoMigration);

        Assert.Equal(2, migrateCode);
        Assert.Equal(2, checkCode);
        Assert.Contains(InsecureOverride.Variable, migrateOutput, StringComparison.Ordinal);
        Assert.Contains(InsecureOverride.Variable, checkOutput, StringComparison.Ordinal);
    }
}
