using System.Globalization;

namespace Columnwright;

/// <summary>
/// What a cell counts as when rows are put in order: a number (dates too), text, or blank. The same rules apply to
/// sorting the grid, to the order declared for a table and to ORDER BY.
/// </summary>
internal readonly record struct SortKey(int Kind, double Number, string Text)
{
    public static readonly SortKey Blank = new(2, 0, string.Empty);

    public bool IsBlank => Kind == 2;

    public static SortKey OfNumber(double number) => new(0, number, string.Empty);

    public static SortKey Of(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Blank;
        return (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
               || FormulaDates.TryParseAnyIso(text, out number)
            ? OfNumber(number)
            : new SortKey(1, 0, text);
    }

    /// <summary>Numbers by value, then text the way people read it; blanks last whichever way it goes.</summary>
    public static int Compare(SortKey a, SortKey b, bool descending, CultureInfo culture)
    {
        if (a.Kind == 2 || b.Kind == 2) return a.Kind.CompareTo(b.Kind);
        int cmp = a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind)
            : a.Kind == 0 ? a.Number.CompareTo(b.Number)
            : NaturalText.Compare(a.Text, b.Text, culture);
        return descending ? -cmp : cmp;
    }
}

/// <summary>
/// Names that have an order of their own: months, weekdays, "Mar 2025" and "Q1 2025". Alphabetical order would put
/// April before January.
/// </summary>
internal static class CalendarNames
{
    private enum Kind { None, Month, Weekday, MonthOfYear, QuarterOfYear }

    private static readonly string[] Months =
    {
        "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"
    };
    private static readonly string[] Weekdays = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };

    /// <summary>The twelve months, for choosing the one a year starts with.</summary>
    public static IReadOnlyList<string> MonthNames => Months;

    /// <summary>The seven days, for choosing the one a week starts with.</summary>
    public static IReadOnlyList<string> WeekdayNames => Weekdays;

    public static bool IsMonth(string? name) => name != null && Read(name).Kind == Kind.Month;

    public static bool IsWeekday(string? name) => name != null && Read(name).Kind == Kind.Weekday;

    /// <summary>
    /// Replaces the names in one column's keys by numbers, if most of its cells hold such names: a word that is not one (a
    /// typing mistake, say) then goes after them, and doesn't turn the whole column alphabetical.
    /// </summary>
    /// <param name="keys">The keys, of which every <paramref name="step"/>th from <paramref name="offset"/> is this column's.</param>
    /// <param name="first">The month a year starts with or the day a week starts with; null = January, Monday.</param>
    /// <returns>True for a column of month or weekday names, which come round again.</returns>
    public static bool Apply(SortKey[] keys, int offset = 0, int step = 1, string? first = null)
    {
        var counts = new int[5];
        int filled = 0;
        for (int i = offset; i < keys.Length; i += step)
        {
            if (keys[i].Kind == 2) continue;
            filled++;
            if (keys[i].Kind == 1) counts[(int)Read(keys[i].Text).Kind]++;
        }

        var kind = Enum.GetValues<Kind>().Where(k => k != Kind.None).FirstOrDefault(k => counts[(int)k] * 2 > filled);
        if (kind == Kind.None) return false;

        int length = kind == Kind.Month ? 12 : 7;
        var start = first == null ? (Kind.None, 0) : Read(first);
        int shift = start.Item1 == kind ? start.Item2 : 0;
        for (int i = offset; i < keys.Length; i += step)
        {
            if (keys[i].Kind != 1) continue;
            var (found, number) = Read(keys[i].Text);
            if (found != kind) continue;
            keys[i] = SortKey.OfNumber(kind is Kind.Month or Kind.Weekday ? (number - shift + length) % length : number);
        }
        return kind is Kind.Month or Kind.Weekday;
    }

    private static (Kind Kind, int Number) Read(string text)
    {
        text = text.Trim();
        if (text.Length is < 3 or > 20) return default;

        int month = Find(Months, text);
        if (month >= 0) return (Kind.Month, month);
        int day = Find(Weekdays, text);
        if (day >= 0) return (Kind.Weekday, day);

        var parts = text.Split(new[] { ' ', '-', '/', ',', '\'' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return default;
        foreach (var (name, digits) in new[] { (parts[0], parts[1]), (parts[1], parts[0]) })
        {
            if (digits.Length is not (2 or 4) ||
                !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int year)) continue;
            if (digits.Length == 2) year += 2000;
            month = Find(Months, name);
            if (month >= 0) return (Kind.MonthOfYear, year * 12 + month);
            if (name.Length == 2 && name[0] is 'Q' or 'q' && name[1] is >= '1' and <= '4')
                return (Kind.QuarterOfYear, year * 4 + name[1] - '1');
        }
        return default;
    }

    /// <summary>The name's place in the list, written in full or as its first three letters ("Sept" and "Thurs" too).</summary>
    private static int Find(string[] names, string text)
    {
        text = text.TrimEnd('.');
        if (text.Length < 3) return -1;
        for (int i = 0; i < names.Length; i++)
            if (names[i].Equals(text, StringComparison.OrdinalIgnoreCase) ||
                (text.Length <= 5 && names[i].StartsWith(text, StringComparison.OrdinalIgnoreCase)))
                return i;
        return -1;
    }
}