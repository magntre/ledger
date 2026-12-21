using System.Reflection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Magntre.Core.Persistence.Tests;

public class AppendFailureTests
{
    [Theory]
    [InlineData(typeof(EntryStoreLog))]
    [InlineData(typeof(AccountStoreLog))]
    public void LogMethods_TakeNoText(Type log)
    {
        var methods = log.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        Assert.Equal(4, methods.Length);
        var parameters = methods.SelectMany(method => method.GetParameters());

        Assert.All(parameters, parameter => Assert.NotEqual(typeof(string), parameter.ParameterType));
        Assert.All(parameters, parameter => Assert.True(
            parameter.ParameterType == typeof(ILogger) || parameter.ParameterType == typeof(Guid) || parameter.ParameterType == typeof(long)));
    }

    [Theory]
    [InlineData("23505", "ux_entries_external_id", true)]
    [InlineData("23505", "pk_entries", false)]
    [InlineData("23503", "ux_entries_external_id", false)]
    [InlineData("55P03", null, false)]
    public void ExternalIdCollision_NeedsTheCodeAndTheIndex(string state, string? constraint, bool expected)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, constraint));

        Assert.Equal(expected, AppendFailure.IsExternalIdCollision(failure));
        Assert.Equal(expected, AppendFailure.IsExternalIdCollision(Postgres(state, constraint)));
    }

    [Theory]
    [InlineData("23505", "ux_accounts_external_id", true)]
    [InlineData("23505", "ux_entries_external_id", false)]
    [InlineData("23503", "ux_accounts_external_id", false)]
    [InlineData("55P03", null, false)]
    public void AccountKeyCollision_NeedsTheCodeAndTheIndex(string state, string? constraint, bool expected)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, constraint));

        Assert.Equal(expected, AppendFailure.IsAccountKeyCollision(failure));
        Assert.Equal(expected, AppendFailure.IsAccountKeyCollision(Postgres(state, constraint)));
    }

    [Theory]
    [InlineData("23503", "FK_accounts_ledgers_tenant_id_ledger_id", true)]
    [InlineData("23503", "FK_entries_ledgers_tenant_id_ledger_id", false)]
    [InlineData("23505", "FK_accounts_ledgers_tenant_id_ledger_id", false)]
    [InlineData("55P03", null, false)]
    public void MissingLedger_NeedsTheCodeAndTheLedgerKeyOfAccounts(string state, string? constraint, bool expected)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, constraint));

        Assert.Equal(expected, AppendFailure.IsMissingLedger(failure));
        Assert.Equal(expected, AppendFailure.IsMissingLedger(Postgres(state, constraint)));
    }

    [Theory]
    [InlineData("55P03", true)]
    [InlineData("57014", false)]
    [InlineData("40P01", false)]
    public void LockTimeout_IsOnlyTheLockNotAvailableCode(string state, bool expected)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, null));

        Assert.Equal(expected, AppendFailure.IsLockTimeout(failure));
        Assert.False(AppendFailure.IsLockTimeout(new InvalidOperationException()));
    }

    private static PostgresException Postgres(string state, string? constraint) =>
        new("text", "ERROR", "ERROR", state, constraintName: constraint);
}
