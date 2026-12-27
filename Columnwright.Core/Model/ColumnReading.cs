using System.Globalization;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>How the dates or amounts of a column from elsewhere are written.</summary>
internal enum Reading { AsIs, YearFirst, MonthFirst, DayFirst, DecimalPoint, DecimalComma }

/// <summary>What the values of a column look like.</summary>
/// <param name="Column">Its place among the columns.</param>
/// <param name="Choices">The ways it can be read that make a difference, not counting as it is.</param>
/// <param name="Suggested">The one that the data itself points to, or null if it could be either and someone has to say.</param>
internal sealed record ColumnGuess(int Column, IReadOnlyList<Reading> Choices, Reading? Suggested);

/// <summary>
/// Dates and amounts as other programs write them, turned into what a cell stores: yyyy-mm-dd and plain numbers. Whether
/// 3/4/2026 is in March or April can't be told from the value, so it is worked out for a whole column, and left open when
/// nothing in the column settles it.
/// </summary>
internal static class ColumnReading
{
    // How each is called in [external] convert.
    private static readonly (Reading Reading, string Name)[] Names =
    {
        (Reading.YearFirst, "year first"), (Reading.MonthFirst, "month first"), (Reading.DayFirst, "day first"),
        (Reading.DecimalPoint, "1,234.50"), (Reading.DecimalComma, "1.234,50")
    };

    private static readonly string[] Months =
        { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

    private const string Time = @"(?:(?:T|,?\s+)(?<h>\d{1,2}):(?<n>\d{2})(?::(?<s>\d{2})(?:\.\d+)?)?(?:\s*(?<half>[AaPp])\.?[Mm]\.?)?)?$";

    private static readonly Regex YearNumeric =
        new(@"^(?<y>\d{4})(?<sep>[/.\-])(?<m>\d{1,2})\k<sep>(?<d>\d{1,2})" + Time, RegexOptions.CultureInvariant);
    private static readonly Regex Numeric =
        new(@"^(?<a>\d{1,2})(?<sep>[/.\-])(?<b>\d{1,2})\k<sep>(?<y>\d{4}|\d{2})" + Time, RegexOptions.CultureInvariant);
    private static readonly Regex DayMonthName =
        new(@"^(?<d>\d{1,2})[\s\-/.]*(?<m>[A-Za-z]{3,9})[\s\-/.,]*(?<y>\d{4}|\d{2})" + Time, RegexOptions.CultureInvariant);
    private static readonly Regex MonthNameDay =
        new(@"^(?<m>[A-Za-z]{3,9})\.?\s+(?<d>\d{1,2}),?\s+(?<y>\d{4})" + Time, RegexOptions.CultureInvariant);

    // Three capitals alone could be the start of a product code, so only currencies are taken for one.
    private const string Symbol = @"[A-Z]{0,3}\p{Sc}|USD|EUR|GBP|JPY|CHF|CAD|AUD|NZD|SEK|NOK|DKK|PLN|CZK|HUF|INR|CNY|HKD|SGD|ZAR|BRL|MXN|KRW|TRY|ILS|AED";
    private static readonly Regex Amount = new(
        @"^(?<s1>[-+])?\s*(?<cur>" + Symbol + @")?\s*(?<s2>[-+])?\s*(?<number>[\d.,][\d.,' ]*?)\s*(?<cur2>" + Symbol + @")?(?<s3>-)?$",
        RegexOptions.CultureInvariant);
    private static readonly Regex PlainNumber = new(@"^-?\d+(\.\d+)?([eE][-+]?\d+)?$", RegexOptions.CultureInvariant);
    private static readonly Regex PointNumber =
        new(@"^(?:\d{1,3}(?<g>[,' ])\d{3}(?:\k<g>\d{3})*|\d+)?(?:\.\d+)?$", RegexOptions.CultureInvariant);
    private static readonly Regex CommaNumber =
        new(@"^(?:\d{1,3}(?<g>[.' ])\d{3}(?:\k<g>\d{3})*|\d+)?(?:,\d+)?$", RegexOptions.CultureInvariant);

    public static bool IsDate(Reading how) => how is Reading.YearFirst or Reading.MonthFirst or Reading.DayFirst;

    public static string Name(Reading how) => Names.First(n => n.Reading == how).Name;

    /// <summary>One entry of [external] convert, such as <c>Date: day first</c>.</summary>
    public static string Write(string column, Reading how) => $"{column}: {Name(how)}";

    /// <summary>The column and reading of an entry of [external] convert, or null if it isn't one.</summary>
    public static (string Column, Reading How)? Parse(string entry)
    {
        int colon = entry.LastIndexOf(':');
        if (colon <= 0) return null;
        string name = entry[(colon + 1)..].Trim();
        var found = Names.FirstOrDefault(n => n.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return found.Name == null ? null : (entry[..colon].Trim(), found.Reading);
    }

    public static string AllNames => string.Join(", ", Names.Select(n => $"\"{n.Name}\""));

    /// <summary>What a cell stores for <paramref name="text"/>, or null if it isn't written that way.</summary>
    public static string? Read(string text, Reading how) =>
        how == Reading.AsIs ? text : IsDate(how) ? ReadDate(text, how) : ReadAmount(text, how);

    // ── Dates ───────────────────────────────────────────────────────────

    private static string PlainSpaces(string text) => text.Replace('\u202F', ' ').Replace('\u00A0', ' ').Trim();

    private static string? ReadDate(string text, Reading how)
    {
        text = PlainSpaces(text);
        int month, day;
        // A year in front is followed by the month, whatever the rest of the column does.
        Match match = YearNumeric.Match(text);
        if (match.Success)
            (month, day) = (Number(match.Groups["m"].Value), Number(match.Groups["d"].Value));
        else if (how == Reading.YearFirst) return null;
        else if ((match = Numeric.Match(text)).Success)
        {
            int first = Number(match.Groups["a"].Value), second = Number(match.Groups["b"].Value);
            (month, day) = how == Reading.MonthFirst ? (first, second) : (second, first);
        }
        else
        {
            match = DayMonthName.Match(text);
            if (!match.Success) match = MonthNameDay.Match(text);
            if (!match.Success) return null;
            string name = match.Groups["m"].Value;
            month = Array.IndexOf(Months, name[..3].ToLowerInvariant()) + 1;
            if (month == 0 || !IsMonthName(name, month)) return null;
            day = Number(match.Groups["d"].Value);
        }

        int year = Year(match.Groups["y"].Value);
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        var date = new DateTime(year, month, day);
        if (match.Groups["h"].Success)
        {
            int hour = Number(match.Groups["h"].Value), minute = Number(match.Groups["n"].Value);
            int second = match.Groups["s"].Success ? Number(match.Groups["s"].Value) : 0;
            if (match.Groups["half"].Success)
            {
                if (hour is < 1 or > 12) return null;
                hour = hour % 12 + (match.Groups["half"].Value is "p" or "P" ? 12 : 0);
            }
            if (hour > 23 || minute > 59 || second > 59) return null;
            date = date.Add(new TimeSpan(hour, minute, second));
        }
        return ColumnFormat.Iso(date);
    }

    private static int Number(string digits) => int.Parse(digits, CultureInfo.InvariantCulture);

    private static int Year(string digits) =>
        digits.Length == 4 ? Number(digits) : CultureInfo.InvariantCulture.Calendar.ToFourDigitYear(Number(digits));

    private static bool IsMonthName(string name, int month)
    {
        string full = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);
        return name.Length == 3 || name.Equals(full, StringComparison.OrdinalIgnoreCase) || name.Equals("Sept", StringComparison.OrdinalIgnoreCase);
    }

    // ── Amounts ─────────────────────────────────────────────────────────

    private static string? ReadAmount(string text, Reading how)
    {
        text = PlainSpaces(text).Replace('\u2212', '-').Replace('\u2019', '\'');
        if (how == Reading.DecimalPoint && PlainNumber.IsMatch(text)) return text;

        bool negative = text.Length > 2 && text[0] == '(' && text[^1] == ')';
        if (negative) text = text[1..^1].Trim();
        var match = Amount.Match(text);
        if (!match.Success || (match.Groups["cur"].Success && match.Groups["cur2"].Success)) return null;

        var signs = new[] { "s1", "s2", "s3" }.Where(s => match.Groups[s].Success).Select(s => match.Groups[s].Value).ToList();
        if (signs.Count > (negative ? 0 : 1)) return null;
        negative |= signs.Contains("-");

        string number = match.Groups["number"].Value;
        var pattern = how == Reading.DecimalPoint ? PointNumber : CommaNumber;
        if (!pattern.IsMatch(number)) return null;

        char point = how == Reading.DecimalPoint ? '.' : ',';
        int at = number.IndexOf(point);
        string whole = string.Concat((at < 0 ? number : number[..at]).Where(char.IsAsciiDigit));
        string plain = (whole.Length == 0 ? "0" : whole) + (at < 0 ? string.Empty : "." + number[(at + 1)..]);
        return negative && plain.Any(c => c is >= '1' and <= '9') ? "-" + plain : plain;
    }

    private static string? CurrencyOf(string value)
    {
        string text = PlainSpaces(value).Replace('\u2212', '-');
        if (text.Length > 2 && text[0] == '(' && text[^1] == ')') text = text[1..^1].Trim();
        var match = Amount.Match(text);
        return !match.Success ? null
            : match.Groups["cur"].Success ? match.Groups["cur"].Value
            : match.Groups["cur2"].Success ? match.Groups["cur2"].Value : null;
    }

    /// <summary>The currencies the amounts are in. Plain numbers have none.</summary>
    public static IReadOnlyList<string> Currencies(IEnumerable<string> values) =>
        values.Select(CurrencyOf).OfType<string>().Distinct().ToList();

    /// <summary>The format that shows converted values as what they are, or null for numbers without a currency.</summary>
    public static ColumnFormat? FormatFor(IReadOnlyList<string> values, Reading how)
    {
        if (how == Reading.AsIs) return null;
        if (IsDate(how)) return ColumnFormat.Date();
        if (Currencies(values) is not [var currency]) return null;
        bool cents = values.Select(v => Read(v, how)).Any(v => v != null && v.Contains('.'));
        return ColumnFormat.Currency(currency, cents ? 2 : 0);
    }

    // ── Guessing ────────────────────────────────────────────────────────

    /// <summary>
    /// The columns whose values would be stored differently if read as dates or amounts. A few that aren't written that way,
    /// such as "n/a", don't matter: they stay text.
    /// </summary>
    public static IReadOnlyList<ColumnGuess> Guess(int columns, IReadOnlyList<string[]> rows)
    {
        var values = Enumerable.Range(0, columns)
            .Select(c => rows.Select(r => r[c]).Where(v => !Missing.Contains(v.Trim())).Distinct().ToList()).ToList();
        var guesses = new List<ColumnGuess>();
        for (int c = 0; c < columns; c++)
            if ((GuessDates(values[c]) ?? GuessAmounts(values[c])) is { } found)
                guesses.Add(new ColumnGuess(c, found.Choices, found.Suggested));

        // One file is written in one way: a column that could be either goes by the others, if they agree.
        Reading? Settled(params Reading[] among)
        {
            var settled = guesses.Where(g => g.Choices.Count == 1 && among.Contains(g.Choices[0])).Select(g => g.Choices[0]).Distinct().ToList();
            return settled.Count == 1 ? settled[0] : null;
        }
        var dates = Settled(Reading.MonthFirst, Reading.DayFirst);
        var amounts = Settled(Reading.DecimalPoint, Reading.DecimalComma);

        // 1.234 is a plain number, unless the file writes its decimals with a comma.
        if (amounts == Reading.DecimalComma)
            for (int c = 0; c < columns; c++)
                if (values[c].Count > 0 && guesses.All(g => g.Column != c) && values[c].Any(v => v.Contains('.')) &&
                    values[c].All(v => Read(v, Reading.DecimalComma) != null))
                    guesses.Add(new ColumnGuess(c, new[] { Reading.DecimalComma }, Reading.DecimalComma));

        return guesses
            .Select(g => g with { Suggested = g.Suggested ?? (IsDate(g.Choices[0]) ? dates : amounts) })
            .OrderBy(g => g.Column).ToList();
    }

    // What stands for no value says nothing about how the others are written.
    private static readonly HashSet<string> Missing = new(StringComparer.OrdinalIgnoreCase)
        { "", "-", "--", "\u2013", "\u2014", ".", "?", "n/a", "#n/a", "na", "none", "null", "tbd" };

    // At least four in five values have to be written so for the column to count as one.
    private static bool Enough(int read, IReadOnlyCollection<string> values) => read > 0 && read * 5 >= values.Count * 4;

    private static (IReadOnlyList<Reading> Choices, Reading? Suggested)? GuessDates(List<string> values)
    {
        if (values.Count == 0) return null;
        int Count(Reading how) => values.Count(v => ReadDate(v, how) != null);
        int year = Count(Reading.YearFirst), month = Count(Reading.MonthFirst), day = Count(Reading.DayFirst);
        int most = Math.Max(month, day); // both read what has the year first as well
        if (!Enough(most, values)) return null;

        if (year == most)
            return values.All(v => ReadDate(v, Reading.YearFirst) is not { } iso || iso == v)
                ? null // already as a cell stores it
                : (new[] { Reading.YearFirst }, Reading.YearFirst);
        if (month != day)
        {
            var how = month > day ? Reading.MonthFirst : Reading.DayFirst;
            return (new[] { how }, how);
        }
        if (values.Any(v => ReadDate(v, Reading.MonthFirst) != ReadDate(v, Reading.DayFirst)))
            return (new[] { Reading.MonthFirst, Reading.DayFirst }, null);
        // The same either way, as when the month is a name.
        var same = values.Any(v => char.IsLetter(v.Trim()[0])) ? Reading.MonthFirst : Reading.DayFirst;
        return (new[] { same }, same);
    }

    private static (IReadOnlyList<Reading> Choices, Reading? Suggested)? GuessAmounts(List<string> values)
    {
        if (values.Count == 0 || values.All(v => PlainNumber.IsMatch(v))) return null;
        int Count(Reading how) => values.Count(v => ReadAmount(v, how) != null);
        int point = Count(Reading.DecimalPoint), comma = Count(Reading.DecimalComma);
        if (!Enough(Math.Max(point, comma), values)) return null;
        // Without their signs, dollars and euros in one column would be the same.
        if (Currencies(values).Count > 1) return null;

        if (point != comma)
        {
            var how = point > comma ? Reading.DecimalPoint : Reading.DecimalComma;
            return values.All(v => (ReadAmount(v, how) ?? v) == v) ? null : (new[] { how }, how);
        }
        if (values.Any(v => ReadAmount(v, Reading.DecimalPoint) != ReadAmount(v, Reading.DecimalComma)))
            return (new[] { Reading.DecimalPoint, Reading.DecimalComma }, null);
        return values.All(v => (ReadAmount(v, Reading.DecimalPoint) ?? v) == v)
            ? null
            : (new[] { Reading.DecimalPoint }, Reading.DecimalPoint);
    }
}
