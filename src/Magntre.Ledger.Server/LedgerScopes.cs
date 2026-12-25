using Magntre.Sdk.Grpc;

namespace Magntre.Ledger.Server;

internal static class LedgerScopes
{
    public static readonly IReadOnlyList<TargetScope> All =
    [
        new("ledger.read", ["/magntre.ledger.v1.LedgerService/GetBalance", "/magntre.ledger.v1.LedgerService/GetTrialBalance", "/magntre.ledger.v1.LedgerService/ListAccountLines", "/magntre.ledger.v1.LedgerService/ListAccounts", "/magntre.ledger.v1.LedgerService/GetEntry"]),
        new("ledger.post", ["/magntre.ledger.v1.LedgerService/AppendEntry"]),
        new("ledger.accounts", ["/magntre.ledger.v1.LedgerService/CreateAccount"]),
        new("ledger.ledgers", ["/magntre.ledger.v1.LedgerService/CreateLedger"]),
        new("ledger.lock", ["/magntre.ledger.v1.LedgerService/LockPeriod"]),
    ];
}
