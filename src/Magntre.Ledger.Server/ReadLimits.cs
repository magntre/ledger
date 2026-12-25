namespace Magntre.Ledger.Server;

internal sealed record ReadLimits(int MaxTrialBalanceRows, int MaxPageSize)
{
    public const int DefaultTrialBalanceRows = 5_000;
    public const int LargestTrialBalanceRows = 10_000;
    public const int DefaultPageSize = 1_000;
    public const int LargestPageSize = 10_000;
}
