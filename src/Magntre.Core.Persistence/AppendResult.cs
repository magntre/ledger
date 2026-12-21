namespace Magntre.Core.Persistence;

public closed record class AppendResult;

public sealed record Appended(StoredEntry Entry) : AppendResult;
