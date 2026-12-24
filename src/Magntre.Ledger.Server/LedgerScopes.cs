using Magntre.Sdk.Grpc;

namespace Magntre.Ledger.Server;

internal static class LedgerScopes
{
    public static readonly IReadOnlyList<TargetScope> All =
    [
        new("ledger.read", []),
        new("ledger.post", []),
        new("ledger.accounts", ["/magntre.ledger.v1.LedgerService/CreateAccount"]),
        new("ledger.ledgers", ["/magntre.ledger.v1.LedgerService/CreateLedger"]),
        new("ledger.lock", []),
    ];
}
