using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public sealed class DatabaseFailureTests
{
    private static PostgresException Postgres(string state) => new("text", "ERROR", "ERROR", state);

    [Theory]
    [InlineData("57P01")]
    [InlineData("53300")]
    [InlineData("40001")]
    public void A_passing_failure_of_the_server_is_unavailable(string state) =>
        Assert.True(DatabaseFailure.IsUnavailable(new DbUpdateException("save", Postgres(state))));

    [Fact]
    public void A_statement_stopped_by_its_time_limit_is_told_apart()
    {
        var stopped = new DbUpdateException("save", Postgres("57014"));

        Assert.True(DatabaseFailure.IsTimeLimit(stopped));
        Assert.False(DatabaseFailure.IsUnavailable(stopped));
        Assert.False(DatabaseFailure.IsTimeLimit(new DbUpdateException("save", Postgres("40001"))));
        Assert.False(DatabaseFailure.IsTimeLimit(new NpgsqlException("pool", new TimeoutException())));
    }

    [Theory]
    [InlineData("23505")]
    [InlineData("28P01")]
    [InlineData("42501")]
    public void Another_refusal_of_the_server_is_not(string state) =>
        Assert.False(DatabaseFailure.IsUnavailable(new InvalidOperationException("wrapped", Postgres(state))));

    [Fact]
    public void A_server_that_cannot_be_reached_or_a_full_pool_is_unavailable()
    {
        var refused = new NpgsqlException("connect", new SocketException((int)SocketError.ConnectionRefused));
        var full = new NpgsqlException("pool", new TimeoutException());

        Assert.True(DatabaseFailure.IsUnavailable(new InvalidOperationException("transient", refused)));
        Assert.True(DatabaseFailure.IsUnavailable(full));
    }

    [Fact]
    public void A_fault_of_the_program_is_not_unavailable() =>
        Assert.False(DatabaseFailure.IsUnavailable(new InvalidOperationException("no tenant")));

    [Fact]
    public void The_kind_names_the_cause_and_the_state_but_no_text()
    {
        var wrapped = new DbUpdateException("billing:main", new PostgresException("billing:main", "ERROR", "ERROR", "23505"));

        Assert.Equal("PostgresException 23505", DatabaseFailure.Kind(wrapped));
        Assert.Equal("ArgumentException", DatabaseFailure.Kind(new InvalidOperationException("outer", new ArgumentException("inner"))));
    }
}
