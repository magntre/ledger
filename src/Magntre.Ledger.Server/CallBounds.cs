namespace Magntre.Ledger.Server;

internal sealed record CallBounds(int Server, int Caller, int Tenant)
{
    public const int DefaultServer = 40;
    public const int DefaultCaller = 20;
    public const int DefaultTenant = 10;
    public const int Largest = 10_000;
}
