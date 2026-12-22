namespace Magntre.Ledger.Persistence;

public enum SchemaLockOutcome
{
    Passed,
    Refused,
    Failed,
}

public sealed record SchemaLockResult(SchemaLockOutcome Outcome, string Message);
