using System.Globalization;

namespace Columnwright;

/// <summary>Orders text the way people read it: numbers inside it go by value, so "Year 2" comes before "Year 10".</summary>
/// <remarks>For ordering only. What counts as the same text (filters, =, keys) is not decided here.</remarks>
internal static class NaturalText
{
    /// <summary>Compares ignoring case. Texts that differ only in leading zeros ("Year 1", "Year 01") are not equal.</summary>
    public static int Compare(string a, string b, CultureInfo culture)
    {
        int cmp = culture.CompareInfo.Compare(a, b, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
        return cmp != 0 ? cmp : culture.CompareInfo.Compare(a, b, CompareOptions.IgnoreCase);
    }
}
