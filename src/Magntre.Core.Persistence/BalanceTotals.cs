using System.Globalization;

namespace Magntre.Core.Persistence;

internal static class BalanceTotals
{
    public static bool TryParse(string digits, out Int128 total) =>
        Int128.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out total);
}
