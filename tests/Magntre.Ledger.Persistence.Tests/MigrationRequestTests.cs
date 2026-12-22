using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public sealed class MigrationRequestTests
{
    private const string Connection = "Host=db;Database=ledger;Username=magntre_migrator";

    private static MigrationRequest Parse(string? connection, string? timeout = null, bool allowInsecure = false)
    {
        Assert.True(MigrationRequest.TryParse(connection, timeout, allowInsecure, out var request, out var error), error);
        return request;
    }

    private static string Reject(string? connection, string? timeout = null, bool allowInsecure = false)
    {
        Assert.False(MigrationRequest.TryParse(connection, timeout, allowInsecure, out var request, out var error));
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
    [MemberData(nameof(TlsSettings.Weak), MemberType = typeof(TlsSettings))]
    public void A_setting_that_does_not_check_the_server_is_refused(string setting, string named)
    {
        var error = Reject($"{Connection};{setting}");

        Assert.Contains(named, error, StringComparison.Ordinal);
        Assert.Contains(MigrationRequest.ConnectionVariable, error, StringComparison.Ordinal);
        Assert.Contains("SSL Mode=VerifyFull", error, StringComparison.Ordinal);
        Assert.Contains("Root Certificate", error, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(TlsSettings.Weak), MemberType = typeof(TlsSettings))]
    public void A_setting_that_does_not_check_the_server_is_kept_when_insecure_connections_are_allowed(string setting, string named)
    {
        var request = Parse($"{Connection};{setting}", allowInsecure: true);

        Assert.False(request.VerifiesServer);
        Assert.Equal(named, $"SSL Mode={new NpgsqlConnectionStringBuilder(request.ConnectionString).SslMode}");
    }

    [Theory]
    [MemberData(nameof(TlsSettings.Strong), MemberType = typeof(TlsSettings))]
    public void A_setting_that_checks_the_server_is_accepted(string setting)
    {
        var request = Parse($"{Connection};{setting}");

        Assert.True(request.VerifiesServer);
        Assert.Equal(SslMode.VerifyFull, new NpgsqlConnectionStringBuilder(request.ConnectionString).SslMode);
    }

    [Fact]
    public void Trust_Server_Certificate_is_still_marked_by_npgsql_as_doing_nothing()
    {
        var property = typeof(NpgsqlConnectionStringBuilder).GetProperty("TrustServerCertificate")!;

        var obsolete = Assert.Single(property.GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false).Cast<ObsoleteAttribute>());
        Assert.Contains("does nothing", obsolete.Message, StringComparison.Ordinal);
    }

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
