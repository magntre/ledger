namespace Magntre.Ledger.Persistence;

public sealed record MigrationResult(MigrationOutcome Outcome, string Message, int Applied = 0);
