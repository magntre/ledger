namespace Magntre.Ledger.Persistence;

internal static class Reversal
{
    public static bool Mirrors(IReadOnlyCollection<EntryLine> lines, IReadOnlyCollection<EntryLine> reversed)
    {
        if (lines.Count != reversed.Count)
        {
            return false;
        }

        var unmatched = reversed.CountBy(Swapped).ToDictionary();
        foreach (var line in lines)
        {
            if (!unmatched.TryGetValue(line, out var count) || count == 0)
            {
                return false;
            }

            unmatched[line] = count - 1;
        }

        return true;
    }

    private static EntryLine Swapped(EntryLine line) =>
        new(line.Account, line.Money, line.Side == Side.Debit ? Side.Credit : Side.Debit);
}
