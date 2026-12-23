using Magntre.Ledger.Persistence;

namespace Magntre.Ledger.Server.Tests;

public sealed class ServeCommandTests : IDisposable
{
    private readonly ServeFiles files = new();
    private SchemaLockRequest? checkedRequest;
    private ServeSettings? served;

    public void Dispose() => files.Dispose();

    private async Task<(int Code, string Error)> RunAsync(SchemaLockOutcome check = SchemaLockOutcome.Passed, int servedCode = 0)
    {
        var error = new StringWriter();
        var code = await CommandLine.RunAsync(
            ["serve"],
            files.Environment,
            null,
            new StringWriter(),
            error,
            (_, _) => throw new InvalidOperationException("migrate must not run"),
            (request, _) =>
            {
                checkedRequest = request;
                return Task.FromResult(new SchemaLockResult(check, "the check's reason"));
            },
            (settings, _) =>
            {
                served = settings;
                return Task.FromResult(servedCode);
            },
            TestContext.Current.CancellationToken);
        return (code, error.ToString());
    }

    [Fact]
    public async Task A_good_environment_checks_the_database_and_serves()
    {
        var (code, error) = await RunAsync(servedCode: 1);

        Assert.Equal(1, code);
        Assert.Equal("", error);
        Assert.NotNull(checkedRequest);
        Assert.Equal(checkedRequest, served!.Database);
    }

    [Theory]
    [InlineData(SchemaLockOutcome.Refused, 3)]
    [InlineData(SchemaLockOutcome.Failed, 5)]
    public async Task A_check_that_does_not_pass_stops_the_start(SchemaLockOutcome outcome, int expected)
    {
        var (code, error) = await RunAsync(outcome);

        Assert.Equal(expected, code);
        Assert.Contains("the check's reason", error, StringComparison.Ordinal);
        Assert.Null(served);
    }

    [Fact]
    public async Task A_migration_variable_is_refused_before_anything_is_read()
    {
        files.Environment.Clear();
        files.Environment[MigrationRequest.ConnectionVariable] = "set";

        var (code, error) = await RunAsync();

        Assert.Equal(3, code);
        Assert.Contains("refused (environment)", error, StringComparison.Ordinal);
        Assert.Null(checkedRequest);
        Assert.Null(served);
    }

    [Theory]
    [InlineData(ServeSettings.ListenVariable, "nowhere", 2)]
    [InlineData(ServeSettings.CallerCaVariable, null, 3)]
    public async Task What_the_settings_refuse_ends_the_start_before_the_database(string variable, string? value, int expected)
    {
        files.Environment[variable] = value ?? files.Environment[ServeSettings.ServerCaVariable];

        var (code, error) = await RunAsync();

        Assert.Equal(expected, code);
        Assert.Contains(variable, error, StringComparison.Ordinal);
        Assert.Null(checkedRequest);
        Assert.Null(served);
    }

    [Theory]
    [InlineData(29, true)]
    [InlineData(31, false)]
    public async Task A_certificate_that_ends_within_30_days_is_warned_about(int endsInDays, bool warned)
    {
        files.Serve(files.ServerAuthority.Listener(endsInDays: endsInDays));

        var (code, error) = await RunAsync();

        Assert.Equal(0, code);
        Assert.Equal(warned, error.StartsWith("warning: the server certificate ends", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_insecure_database_override_is_warned_about()
    {
        files.Environment[SchemaLockRequest.ConnectionVariable] = "Host=db;Database=ledger;Username=magntre_server;SSL Mode=Disable";
        files.Environment[InsecureOverride.Variable] = "1";

        var (code, error) = await RunAsync();

        Assert.Equal(0, code);
        Assert.Equal(InsecureOverride.Warning + System.Environment.NewLine, error);
    }
}
