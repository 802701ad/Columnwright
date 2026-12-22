using System.Globalization;

namespace Exceler;

/// <summary>
/// How a column's cells are shown, and how what is typed into them is read. It never checks, rejects or changes what a
/// table already holds: that is what validation rules are for.
/// </summary>
/// <remarks>
/// <para>
/// A date column stores <c>yyyy-mm-dd</c> (with <c>hh:mm[:ss]</c> when there is a time) and shows it the way
/// <see cref="Format"/> says: <c>short</c> or <c>long</c> in the machine's own locale, <c>iso</c>, or a date format as
/// used by TEXT(). Text that is not an ISO date is shown as it is.
/// </para>
/// <para>A type this version doesn't know is kept, so that saving doesn't lose it, and changes nothing on screen.</para>
/// </remarks>
public sealed record ColumnFormat(string Type, string Format)
{
    public const string DateType = "date";
    public const string ShortDate = "short";
    public const string LongDate = "long";
    public const string IsoDate = "iso";

    private static readonly string[] IsoPatterns =
    {
        "yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d",
        "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss",
    };

    public static ColumnFormat Date(string format = ShortDate) => new(DateType, format);

    public bool IsDate => string.Equals(Type, DateType, StringComparison.OrdinalIgnoreCase);

    /// <summary>What a cell holding <paramref name="text"/> shows.</summary>
    public string Show(string text, CultureInfo culture) =>
        IsDate && TryReadIso(text, out DateTime date) ? ShowDate(date, culture) : text;

    /// <summary>As <see cref="Show"/>, for a formula that gave a number: in a date column it is a date serial number.</summary>
    internal string ShowNumber(double serial, string text, CultureInfo culture) =>
        IsDate && FormulaDates.InRange(serial)
            ? ShowDate(FormulaDates.ToDateTime(Math.Round(serial * 86400) / 86400), culture)
            : text;

    /// <summary>
    /// What to store when <paramref name="typed"/> is entered into a cell: a date written the local way (or loosely,
    /// such as 2026-3-4) becomes ISO. Formulas and anything not recognised are kept exactly as typed.
    /// </summary>
    public string ToStored(string typed, CultureInfo culture)
    {
        if (!IsDate || typed.StartsWith('=')) return typed;
        if (!TryReadIso(typed, out DateTime date) && !TryReadLocal(typed, culture, out date)) return typed;
        return Iso(date);
    }

    private string ShowDate(DateTime date, CultureInfo culture)
    {
        bool hasTime = date.TimeOfDay != TimeSpan.Zero;
        string time = hasTime ? " " + date.ToString("t", culture) : string.Empty;
        return Format.ToLowerInvariant() switch
        {
            ShortDate or "" => date.ToString("d", culture) + time,
            LongDate => date.ToString("D", culture) + time,
            IsoDate => Iso(date),
            _ => FormulaFormat.Text(FormulaValue.FromNumber(FormulaDates.ToSerial(date)), Format).ToDisplay(),
        };
    }

    private static string Iso(DateTime date)
    {
        string pattern = date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd"
            : date.Second == 0 ? "yyyy-MM-dd HH:mm"
            : "yyyy-MM-dd HH:mm:ss";
        return date.ToString(pattern, CultureInfo.InvariantCulture);
    }

    private static bool TryReadIso(string text, out DateTime date) =>
        DateTime.TryParseExact(text.Trim(), IsoPatterns, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>
    /// Reads the locale's short and long date forms, and dates with a month name. A year is always required, so that
    /// text such as "3/4" or "1.5" is not turned into a date by accident.
    /// </summary>
    private static bool TryReadLocal(string text, CultureInfo culture, out DateTime date)
    {
        var formats = culture.DateTimeFormat;
        string shortDate = formats.ShortDatePattern;
        string fullYear = shortDate.Contains("yyyy") ? shortDate : shortDate.Replace("yy", "yyyy");
        // "d" and "M" also accept two digits, so a locale that writes 04/03/2026 still takes 4/3/2026.
        string loose = fullYear.Contains("MMM") ? fullYear : fullYear.Replace("dd", "d").Replace("MM", "M");
        string[] dates =
        {
            loose, loose.Replace("yyyy", "yy"), formats.LongDatePattern,
            "d MMM yyyy", "MMM d, yyyy", "d MMMM yyyy", "MMMM d, yyyy",
        };
        string[] patterns = dates
            .SelectMany(d => new[] { d, d + " " + formats.ShortTimePattern, d + " " + formats.LongTimePattern })
            .Select(PlainSpaces)
            .ToArray();

        return DateTime.TryParseExact(PlainSpaces(text.Trim()), patterns, culture, DateTimeStyles.AllowWhiteSpaces, out date);
    }

    /// <summary>Some locales put a no-break space before AM/PM, which nobody types.</summary>
    private static string PlainSpaces(string text) => text.Replace('\u202F', ' ').Replace('\u00A0', ' ');
}
