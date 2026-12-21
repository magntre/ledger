using System.Globalization;

namespace Magntre.Core.Persistence;

internal static class BalanceTotals
{
    public static bool TryParse(string digits, out long total) =>
        long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out total);
}
