using System.Collections.Frozen;

namespace Magntre.Ledger.Server;

internal sealed record LockCallers(FrozenSet<string> Names)
{
    public static readonly LockCallers None = new(FrozenSet<string>.Empty);

    public static LockCallers? Parse(string? list)
    {
        if (string.IsNullOrWhiteSpace(list))
        {
            return None;
        }

        try
        {
            return new(list.Split(',', StringSplitOptions.TrimEntries)
                .Select(name => new CallerName(name).Value)
                .ToFrozenSet(StringComparer.Ordinal));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
