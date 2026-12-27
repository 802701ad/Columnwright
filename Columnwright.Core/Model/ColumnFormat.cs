using System.Globalization;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>
/// How a column's cells are shown, and how what is typed into them is read. It never checks, rejects or changes what a
/// table already holds: that is what validations are for.
/// </summary>
/// <remarks>
/// <para>
/// A date column stores <c>yyyy-mm-dd</c> (with <c>hh:mm[:ss]</c> when there is a time) and shows it the way
/// <see cref="Format"/> says: <c>short</c> or <c>long</c> in the machine's own locale, <c>iso</c>, or a date format as
/// used by TEXT(). Text that is not an ISO date is shown as it is.
/// </para>
/// <para>
/// A currency column stores a plain number and shows it with a symbol; <see cref="Format"/> is the symbol and the number
/// of decimals, such as <c>$:2</c>. The symbol is stored so that amounts do not change currency on another machine.
/// </para>
/// <para>
/// A function column shows what the custom function named by <see cref="Format"/> makes of the value. It needs the table's
/// functions, so <see cref="GridModel.GetDisplay"/> does that; <see cref="Show"/> leaves the text alone.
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

    public const string CurrencyType = "currency";
    public const string FunctionType = "function";
    public const string LinkType = "link";
    public const string BacklinksType = "backlinks";

    /// <summary>A column listing the rows of a table that link here through one of its columns.</summary>
    public static ColumnFormat Backlinks(string table, string column) => new(BacklinksType, table + "\n" + column);

    public bool IsBacklinks => string.Equals(Type, BacklinksType, StringComparison.OrdinalIgnoreCase);

    /// <summary>The table and link column of a backlinks column.</summary>
    public (string Table, string Column) BacklinkParts
    {
        get
        {
            int split = Format.IndexOf('\n');
            return split < 0 ? (Format, string.Empty) : (Format[..split], Format[(split + 1)..]);
        }
    }

    public const string MultiLinkType = "links";
    public const string MutualType = "mutual";

    /// <summary>
    /// A column whose cells hold the ID of a row of <paramref name="table"/>, or with <paramref name="several"/> a list of
    /// them. <paramref name="mutual"/> is for links within a table that are the same from both ends. See
    /// GridModel.Links.cs and GridModel.LinkLists.cs.
    /// </summary>
    public static ColumnFormat Link(string table, bool several = false, bool mutual = false) =>
        new(mutual ? MutualType : several ? MultiLinkType : LinkType, table);

    public bool IsLink => string.Equals(Type, LinkType, StringComparison.OrdinalIgnoreCase) || IsMultiLink;

    public bool IsMultiLink => string.Equals(Type, MultiLinkType, StringComparison.OrdinalIgnoreCase) || IsMutual;

    public bool IsMutual => string.Equals(Type, MutualType, StringComparison.OrdinalIgnoreCase);

    public static ColumnFormat Currency(string symbol, int decimals = 2) =>
        new(CurrencyType, symbol + ":" + decimals.ToString(CultureInfo.InvariantCulture));

    public static ColumnFormat Function(string name) => new(FunctionType, name);

    public bool IsDate => string.Equals(Type, DateType, StringComparison.OrdinalIgnoreCase);

    public bool IsCurrency => string.Equals(Type, CurrencyType, StringComparison.OrdinalIgnoreCase);

    public bool IsFunction => string.Equals(Type, FunctionType, StringComparison.OrdinalIgnoreCase);

    /// <summary>The symbol and decimals of a currency format.</summary>
    public (string Symbol, int Decimals) CurrencyParts
    {
        get
        {
            int colon = Format.LastIndexOf(':');
            return colon >= 0 && int.TryParse(Format.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                ? (Format[..colon], Math.Min(n, 10))
                : (Format, 2);
        }
    }

    /// <summary>What a cell holding <paramref name="text"/> shows.</summary>
    public string Show(string text, CultureInfo culture)
    {
        if (IsDate && TryReadIso(text, out DateTime date)) return ShowDate(date, culture);
        if (IsCurrency && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal amount))
            return ShowMoney(amount, culture);
        return text;
    }

    /// <summary>As <see cref="Show"/>, for a formula that gave a number: in a date column it is a date serial number.</summary>
    internal string ShowNumber(double number, string text, CultureInfo culture)
    {
        if (IsDate && FormulaDates.InRange(number))
            return ShowDate(FormulaDates.ToDateTime(Math.Round(number * 86400) / 86400), culture);
        // Numbers too large for decimal are left as they are.
        return IsCurrency && Math.Abs(number) < 1e27 ? ShowMoney((decimal)number, culture) : text;
    }

    /// <summary>The culture's way of writing money, with this column's symbol and decimals.</summary>
    private string ShowMoney(decimal amount, CultureInfo culture)
    {
        var (symbol, decimals) = CurrencyParts;
        var numbers = (NumberFormatInfo)culture.NumberFormat.Clone();
        numbers.CurrencySymbol = symbol;
        numbers.CurrencyDecimalDigits = decimals;
        return amount.ToString("C", numbers);
    }

    /// <summary>
    /// An amount written the local way, such as $1,234.50, as a plain number. A plain number is left alone, and so is
    /// anything whose digit grouping is not exactly right, so that "1,5" is never read as fifteen.
    /// </summary>
    private string? ReadMoney(string typed, CultureInfo culture)
    {
        string text = typed.Trim();
        if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _) && !text.Contains('e')) return null;

        var numbers = culture.NumberFormat;
        bool negative = text.StartsWith('(') && text.EndsWith(')');
        if (negative) text = text[1..^1];
        string symbol = CurrencyParts.Symbol;
        if (symbol.Length > 0) text = text.Replace(symbol, string.Empty, StringComparison.OrdinalIgnoreCase);
        text = PlainSpaces(text).Trim();
        if (text.StartsWith('-'))
        {
            if (negative) return null;
            negative = true;
            text = text[1..].Trim();
        }

        string group = Regex.Escape(PlainSpaces(numbers.CurrencyGroupSeparator));
        string point = Regex.Escape(numbers.CurrencyDecimalSeparator);
        if (!Regex.IsMatch(text, $@"^(\d{{1,3}}({group}\d{{3}})+|\d+)({point}\d*)?$|^{point}\d+$")) return null;

        text = text.Replace(PlainSpaces(numbers.CurrencyGroupSeparator), string.Empty)
            .Replace(numbers.CurrencyDecimalSeparator, ".").TrimEnd('.');
        if (text.StartsWith('.')) text = "0" + text;
        return negative ? "-" + text : text;
    }

    /// <summary>
    /// What to store when <paramref name="typed"/> is entered into a cell: a date written the local way (or loosely,
    /// such as 2026-3-4) becomes ISO. Formulas and anything not recognised are kept exactly as typed.
    /// </summary>
    public string ToStored(string typed, CultureInfo culture)
    {
        if (typed.StartsWith('=')) return typed;
        if (IsCurrency) return ReadMoney(typed, culture) ?? typed;
        if (!IsDate) return typed;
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

    /// <summary>How a cell stores a date.</summary>
    internal static string Iso(DateTime date)
    {
        string pattern = date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd"
            : date.Second == 0 ? "yyyy-MM-dd HH:mm"
            : "yyyy-MM-dd HH:mm:ss";
        return date.ToString(pattern, CultureInfo.InvariantCulture);
    }

    internal static bool TryReadIso(string text, out DateTime date) =>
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
