using Npgsql;

namespace Magntre.Core.Persistence.Tests;

public sealed class MigrationRequestTests
{
    private const string Connection = "Host=db;Database=core;Username=magntre_migrator";

    private static MigrationRequest Parse(string? connection, string? timeout = null)
    {
        Assert.True(MigrationRequest.TryParse(connection, timeout, out var request, out var error), error);
        return request;
    }

    private static string Reject(string? connection, string? timeout = null)
    {
        Assert.False(MigrationRequest.TryParse(connection, timeout, out var request, out var error));
        Assert.Null(request);
        return error!;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_connection_is_rejected(string? connection) =>
        Assert.Contains(MigrationRequest.ConnectionVariable, Reject(connection), StringComparison.Ordinal);

    [Fact]
    public void An_invalid_connection_is_rejected_without_echoing_it()
    {
        var error = Reject("not a connection string;Password=sentinel-secret=");

        Assert.DoesNotContain("sentinel-secret", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Password=sentinel-secret")]
    [InlineData("password = sentinel-secret")]
    [InlineData("Pwd=sentinel-secret")]
    [InlineData("SSL Password=sentinel-secret")]
    public void A_password_in_any_spelling_is_rejected_and_never_echoed(string password)
    {
        var error = Reject($"{Connection};{password}");

        Assert.Contains("password", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sentinel-secret", error, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_password_is_accepted() => Parse($"{Connection};Password=");

    [Fact]
    public void Tls_with_certificate_verification_is_required_unless_the_connection_says_otherwise() =>
        Assert.Equal(SslMode.VerifyFull, new NpgsqlConnectionStringBuilder(Parse(Connection).ConnectionString).SslMode);

    [Theory]
    [InlineData("SSL Mode=Disable", SslMode.Disable)]
    [InlineData("SslMode=Disable", SslMode.Disable)]
    [InlineData("ssl mode=VerifyFull", SslMode.VerifyFull)]
    [InlineData("SSL Mode=Prefer", SslMode.Prefer)]
    public void An_explicit_tls_mode_is_kept(string setting, SslMode expected) =>
        Assert.Equal(expected, new NpgsqlConnectionStringBuilder(Parse($"{Connection};{setting}").ConnectionString).SslMode);

    [Fact]
    public void The_statement_timeout_defaults_to_one_hour() =>
        Assert.Equal(TimeSpan.FromHours(1), Parse(Connection).StatementTimeout);

    [Theory]
    [InlineData("1", 1)]
    [InlineData("5400", 5400)]
    [InlineData("604800", 604800)]
    public void The_statement_timeout_is_in_seconds(string text, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), Parse(Connection, text).StatementTimeout);

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("an hour")]
    [InlineData("604801")]
    [InlineData("99999999999")]
    public void A_bad_statement_timeout_is_rejected(string text) =>
        Assert.Contains(MigrationRequest.StatementTimeoutVariable, Reject(Connection, text), StringComparison.Ordinal);
}
