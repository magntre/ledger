using Npgsql;

namespace Magntre.Core.Persistence.Tests;

public sealed class SchemaLockRequestTests
{
    private const string Connection = "Host=db;Database=core;Username=magntre_server";

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void A_missing_connection_is_rejected_and_names_the_variable(string? connection)
    {
        Assert.False(SchemaLockRequest.TryParse(connection, out _, out var error));
        Assert.Contains(SchemaLockRequest.ConnectionVariable, error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_password_is_rejected_and_never_echoed()
    {
        Assert.False(SchemaLockRequest.TryParse($"{Connection};Password=sentinel-secret", out _, out var error));
        Assert.DoesNotContain("sentinel-secret", error, StringComparison.Ordinal);
        Assert.Contains(SchemaLockRequest.ConnectionVariable, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Tls_with_certificate_verification_is_the_default()
    {
        Assert.True(SchemaLockRequest.TryParse(Connection, out var request, out _));
        Assert.Equal(SslMode.VerifyFull, new NpgsqlConnectionStringBuilder(request.ConnectionString).SslMode);
    }

    [Fact]
    public void An_explicit_tls_mode_is_kept()
    {
        Assert.True(SchemaLockRequest.TryParse($"{Connection};SSL Mode=Disable", out var request, out _));
        Assert.Equal(SslMode.Disable, new NpgsqlConnectionStringBuilder(request.ConnectionString).SslMode);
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
