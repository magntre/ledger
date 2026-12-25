namespace Magntre.Ledger.Server;

internal sealed record ReadLimits(int MaxTrialBalanceRows)
{
    public const int DefaultTrialBalanceRows = 5_000;
    public const int LargestTrialBalanceRows = 10_000;
}
