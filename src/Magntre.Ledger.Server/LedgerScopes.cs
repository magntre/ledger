using Magntre.Sdk.Grpc;

namespace Magntre.Ledger.Server;

internal static class LedgerScopes
{
    public static readonly IReadOnlyList<TargetScope> All =
    [
        new("ledger.read", []),
        new("ledger.post", []),
        new("ledger.accounts", []),
        new("ledger.ledgers", []),
        new("ledger.lock", []),
    ];
}
