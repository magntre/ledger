using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public sealed class SchemaLockRequestTests
{
    private const string Connection = "Host=db;Database=ledger;Username=magntre_server";

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void A_missing_connection_is_rejected_and_names_the_variable(string? connection)
    {
        Assert.False(SchemaLockRequest.TryParse(connection, allowInsecure: false, out _, out var error));
        Assert.Contains(SchemaLockRequest.ConnectionVariable, error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_password_is_rejected_and_never_echoed()
    {
        Assert.False(SchemaLockRequest.TryParse($"{Connection};Password=sentinel-secret", allowInsecure: false, out _, out var error));
        Assert.DoesNotContain("sentinel-secret", error, StringComparison.Ordinal);
        Assert.Contains(SchemaLockRequest.ConnectionVariable, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Tls_with_certificate_verification_is_the_default()
    {
        Assert.True(SchemaLockRequest.TryParse(Connection, allowInsecure: false, out var request, out _));
        Assert.Equal(SslMode.VerifyFull, new NpgsqlConnectionStringBuilder(request.ConnectionString).SslMode);
    }

    [Theory]
    [MemberData(nameof(TlsSettings.Weak), MemberType = typeof(TlsSettings))]
    public void A_setting_that_does_not_check_the_server_is_refused(string setting, string named)
    {
        Assert.False(SchemaLockRequest.TryParse($"{Connection};{setting}", allowInsecure: false, out _, out var error));
        Assert.Contains(named, error, StringComparison.Ordinal);
        Assert.Contains(SchemaLockRequest.ConnectionVariable, error, StringComparison.Ordinal);
        Assert.Contains("SSL Mode=VerifyFull", error, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(TlsSettings.Weak), MemberType = typeof(TlsSettings))]
    public void A_setting_that_does_not_check_the_server_is_kept_when_insecure_connections_are_allowed(string setting, string named)
    {
        Assert.True(SchemaLockRequest.TryParse($"{Connection};{setting}", allowInsecure: true, out var request, out _));
        Assert.False(request.VerifiesServer);
        Assert.Equal(named, $"SSL Mode={new NpgsqlConnectionStringBuilder(request.ConnectionString).SslMode}");
    }

    [Theory]
    [MemberData(nameof(TlsSettings.Strong), MemberType = typeof(TlsSettings))]
    public void A_setting_that_checks_the_server_is_accepted(string setting)
    {
        Assert.True(SchemaLockRequest.TryParse($"{Connection};{setting}", allowInsecure: false, out var request, out _));
        Assert.True(request.VerifiesServer);
    }

    [Fact]
    public void The_check_session_has_its_own_name_and_limits_and_no_pooling()
    {
        var builder = new NpgsqlConnectionStringBuilder(SchemaLock.SessionConnectionString(new SchemaLockRequest(Connection)));

        Assert.False(builder.Pooling);
        Assert.Equal(SchemaLock.ApplicationName, builder.ApplicationName);
        Assert.Equal(10, builder.Timeout);
        Assert.Equal(15, builder.CommandTimeout);
    }
}
