using System.Reflection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public class AppendFailureTests
{
    [Theory]
    [InlineData(typeof(EntryStoreLog), 8)]
    [InlineData(typeof(PeriodLockStoreLog), 4)]
    [InlineData(typeof(AccountStoreLog), 5)]
    [InlineData(typeof(LedgerStoreLog), 3)]
    [InlineData(typeof(BalanceStoreLog), 8)]
    [InlineData(typeof(LineStoreLog), 3)]
    [InlineData(typeof(AccountListStoreLog), 2)]
    [InlineData(typeof(EntryReadStoreLog), 3)]
    public void LogMethods_TakeNoText(Type log, int count)
    {
        var methods = log.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        Assert.Equal(count, methods.Length);
        var parameters = methods.SelectMany(method => method.GetParameters());

        Assert.All(parameters, parameter => Assert.NotEqual(typeof(string), parameter.ParameterType));
        Assert.All(parameters, parameter => Assert.True(
            parameter.ParameterType == typeof(ILogger) || parameter.ParameterType == typeof(Guid) || parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(DateOnly)));
    }

    [Theory]
    [InlineData("23505", "ux_entries_external_id", "ux_entries_external_id", true)]
    [InlineData("23505", "ux_accounts_external_id", "ux_accounts_external_id", true)]
    [InlineData("23505", "ux_ledgers_external_id", "ux_ledgers_external_id", true)]
    [InlineData("23505", "ux_accounts_external_id", "ux_entries_external_id", false)]
    [InlineData("23505", "ux_entries_external_id", "ux_ledgers_external_id", false)]
    [InlineData("23505", "pk_entries", "ux_entries_external_id", false)]
    [InlineData("23503", "ux_ledgers_external_id", "ux_ledgers_external_id", false)]
    [InlineData("55P03", null, "ux_ledgers_external_id", false)]
    public void Collision_NeedsTheCodeAndTheNamedIndex(string state, string? constraint, string index, bool expected)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, constraint));

        Assert.Equal(expected, AppendFailure.IsCollisionOn(failure, index));
        Assert.Equal(expected, AppendFailure.IsCollisionOn(Postgres(state, constraint), index));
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
    [InlineData("23503", "FK_ledger_locks_ledgers_tenant_id_ledger_id", true)]
    [InlineData("23503", "FK_accounts_ledgers_tenant_id_ledger_id", false)]
    [InlineData("23505", "FK_ledger_locks_ledgers_tenant_id_ledger_id", false)]
    public void MissingLockLedger_NeedsTheCodeAndTheLedgerKeyOfLocks(string state, string constraint, bool expected)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, constraint));

        Assert.Equal(expected, AppendFailure.IsMissingLockLedger(failure));
    }

    [Theory]
    [InlineData("23503", "FK_entries_ledgers_tenant_id_ledger_id", true, false)]
    [InlineData("23503", "FK_lines_accounts_tenant_id_ledger_id_account_id", false, true)]
    [InlineData("23503", "FK_lines_entries_tenant_id_ledger_id_entry_id", false, false)]
    [InlineData("23503", "FK_accounts_ledgers_tenant_id_ledger_id", false, false)]
    [InlineData("23505", "FK_entries_ledgers_tenant_id_ledger_id", false, false)]
    [InlineData("23505", "FK_lines_accounts_tenant_id_ledger_id_account_id", false, false)]
    public void MissingReferencesOfAnAppend_NeedTheCodeAndTheirOwnKey(string state, string constraint, bool ledger, bool account)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, constraint));

        Assert.Equal(ledger, AppendFailure.IsMissingEntryLedger(failure));
        Assert.Equal(account, AppendFailure.IsMissingLineAccount(failure));
    }

    [Theory]
    [InlineData("23514", "period_is_open", "The posting date is in a locked period, locked through 2026-12-15.", "2026-12-15")]
    [InlineData("23514", "period_is_open", "The posting date is in a locked period, locked through 2026-12-15 .", null)]
    [InlineData("23514", "period_is_open", "The posting date is in a locked period, locked through 15/12/2026.", null)]
    [InlineData("23514", "period_is_open", "The posting date is in a locked period, locked through .", null)]
    [InlineData("23514", "period_is_open", "The posting date is in a locked period.", null)]
    [InlineData("23514", "entry_balanced", "locked through 2026-12-15.", null)]
    [InlineData("23505", "period_is_open", "locked through 2026-12-15.", null)]
    public void LockedThrough_NeedsTheCodeTheConstraintAndAnIsoDateInTheMessage(string state, string constraint, string message, string? expected)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, constraint, message));

        var expectedDate = expected is null ? (DateOnly?)null : DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expectedDate, AppendFailure.LockedThrough(failure));
        Assert.Equal(expectedDate, AppendFailure.LockedThrough(Postgres(state, constraint, message)));
    }

    [Theory]
    [InlineData("23514", "account_not_overdrawn", "The entry takes an account below zero (account 0b6f3c1e-8a2d-4c5b-9e7f-1a2b3c4d5e6f, currency TOKN.NET1)", "0b6f3c1e-8a2d-4c5b-9e7f-1a2b3c4d5e6f", "TOKN.NET1")]
    [InlineData("23514", "account_not_overdrawn", "The entry takes an account below zero (account 0b6f3c1e-8a2d-4c5b-9e7f-1a2b3c4d5e6f, currency USD)", "0b6f3c1e-8a2d-4c5b-9e7f-1a2b3c4d5e6f", "USD")]
    [InlineData("23514", "account_not_overdrawn", "The entry takes an account below zero (account 00000000-0000-0000-0000-000000000000, currency USD)", null, null)]
    [InlineData("23514", "account_not_overdrawn", "The entry takes an account below zero (account 0b6f3c1e-8a2d-4c5b-9e7f-1a2b3c4d5e6f, currency usd)", null, null)]
    [InlineData("23514", "account_not_overdrawn", "The entry takes an account below zero (account 0b6f3c1e, currency USD)", null, null)]
    [InlineData("23514", "account_not_overdrawn", "The entry takes an account below zero (account 0b6f3c1e-8a2d-4c5b-9e7f-1a2b3c4d5e6f, currency USD).", null, null)]
    [InlineData("23514", "account_not_overdrawn", "The entry takes an account below zero", null, null)]
    [InlineData("23514", "entry_balanced", "(account 0b6f3c1e-8a2d-4c5b-9e7f-1a2b3c4d5e6f, currency USD)", null, null)]
    [InlineData("23505", "account_not_overdrawn", "(account 0b6f3c1e-8a2d-4c5b-9e7f-1a2b3c4d5e6f, currency USD)", null, null)]
    public void OverdrawnAccount_NeedsTheCodeTheConstraintAndTheAccountAndCurrencyInTheMessage(string state, string constraint, string message, string? account, string? currency)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, constraint, message));

        var expected = account is null ? null : new Overdrawn(new AccountId(Guid.Parse(account)), CurrencyCode.Parse(currency!));
        Assert.Equal(expected, AppendFailure.OverdrawnAccount(failure));
        Assert.Equal(expected, AppendFailure.OverdrawnAccount(Postgres(state, constraint, message)));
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

    [Theory]
    [InlineData("57014", true)]
    [InlineData("55P03", false)]
    [InlineData("40P01", false)]
    public void StatementTimeout_IsOnlyTheQueryCanceledCode(string state, bool expected)
    {
        var failure = new InvalidOperationException("wrapped", Postgres(state, null));

        Assert.Equal(expected, AppendFailure.IsStatementTimeout(failure));
        Assert.Equal(expected, AppendFailure.IsStatementTimeout(Postgres(state, null)));
        Assert.False(AppendFailure.IsStatementTimeout(new InvalidOperationException()));
    }

    private static PostgresException Postgres(string state, string? constraint, string message = "text") =>
        new(message, "ERROR", "ERROR", state, constraintName: constraint);
}
