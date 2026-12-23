using Magntre.Sdk.Grpc;

namespace Magntre.Ledger.Server;

internal static class LedgerScopes
{
    public static readonly IReadOnlyList<TargetScope> All =
    [
        new("read", []),
        new("post", []),
        new("accounts", []),
        new("ledgers", []),
        new("lock", []),
    ];
}
