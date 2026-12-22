namespace Magntre.Ledger.Persistence;

internal static class KeyRace
{
    public static async Task<T> RetryOnceAsync<T>(Func<Task<T>> work, string index, Action onRace)
    {
        try
        {
            return await work();
        }
        catch (Exception failure) when (AppendFailure.IsCollisionOn(failure, index))
        {
            onRace();
            return await work();
        }
    }
}
