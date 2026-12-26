using System.Globalization;
using System.Text;

namespace Columnwright;

/// <summary>
/// The formatting behind TEXT(value, format), following Excel's format codes for the common cases.
/// <para>
/// Numbers: <c>0</c> and <c>#</c> are digit places, <c>.</c> the decimal point, <c>,</c> between digit places groups
/// thousands, <c>%</c> multiplies by 100. Text in "quotes", a backslash-escaped character, and symbols such as $ - ( ) are
/// copied as they are. A format may have up to three sections (positive;negative;zero).
/// </para>
/// <para>
/// Dates: <c>yyyy yy mmmm mmm mm m dddd ddd dd d hh h ss s AM/PM</c>. An <c>m</c> next to hours or seconds is minutes.
/// Month and day names are English.
/// </para>
/// </summary>
internal static class FormulaFormat
{
    public static FormulaValue Text(FormulaValue value, string format)
    {
        if (value.IsError) return value;

        var sections = SplitSections(format);
        double number = 0;
        bool isNumber = value.Kind is FormulaValue.Kinds.Blank or FormulaValue.Kinds.Number || value.TryGetNumber(out number);
        if (value.Kind is FormulaValue.Kinds.Number or FormulaValue.Kinds.Blank) value.TryGetNumber(out number);

        // Pick the section by sign (before looking at the value as a date, so "yyyy;;" style formats still work).
        int pick = !isNumber ? 0 : number > 0 ? 0 : number < 0 ? (sections.Count > 1 ? 1 : 0) : (sections.Count > 2 ? 2 : 0);
        string section = sections[pick];

        if (IsDateFormat(section))
        {
            if (!isNumber)
            {
                if (value.Kind != FormulaValue.Kinds.Text || !FormulaDates.TryParseIso(value.ToDisplay(), out number))
                    return value; // not a date: shown unchanged
            }
            return FormatDate(section, number);
        }

        if (!isNumber) return value; // text is shown unchanged
        bool autoMinus = number < 0 && pick == 0;
        return FormatNumber(section, number, autoMinus);
    }

    // ── sections ────────────────────────────────────────────────────────

    private static List<string> SplitSections(string format)
    {
        var sections = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c == '"') quoted = !quoted;
            if (c == '\\' && i + 1 < format.Length) { sb.Append(c).Append(format[++i]); continue; }
            if (c == ';' && !quoted) { sections.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(c);
        }
        sections.Add(sb.ToString());
        return sections;
    }

    /// <summary>Dates and times are recognised by their letters (y, d, h, s, or a month name), outside quotes.</summary>
    private static bool IsDateFormat(string section)
    {
        bool quoted = false;
        for (int i = 0; i < section.Length; i++)
        {
            char c = section[i];
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted) continue;
            if (c == '\\') { i++; continue; }
            if (char.ToLowerInvariant(c) is 'y' or 'd' or 'h' or 's') return true;
            if (char.ToLowerInvariant(c) == 'm' && i + 2 < section.Length
                && char.ToLowerInvariant(section[i + 1]) == 'm' && char.ToLowerInvariant(section[i + 2]) == 'm') return true;
        }
        return false;
    }

    // ── numbers ─────────────────────────────────────────────────────────

    private static FormulaValue FormatNumber(string section, double number, bool autoMinus)
    {
        // Split into literal text before the digit places, the digit places themselves, and literal text after.
        var before = new StringBuilder();
        var places = new StringBuilder();
        var after = new StringBuilder();
        bool percent = false, seenPlaces = false, closed = false;

        for (int i = 0; i < section.Length; i++)
        {
            char c = section[i];
            if (c == '"')
            {
                int end = section.IndexOf('"', i + 1);
                string literal = end < 0 ? section[(i + 1)..] : section.Substring(i + 1, end - i - 1);
                (seenPlaces ? after : before).Append(literal);
                i = end < 0 ? section.Length : end;
                if (seenPlaces) closed = true;
                continue;
            }
            if (c == '\\' && i + 1 < section.Length) { (seenPlaces ? after : before).Append(section[++i]); if (seenPlaces) closed = true; continue; }

            bool isPlace = c is '0' or '#' or '?' || ((c is '.' or ',') && (seenPlaces ? !closed : HasPlaceAhead(section, i)));
            if (isPlace && !closed)
            {
                seenPlaces = true;
                places.Append(c == '?' ? '#' : c);
                continue;
            }

            if (c == '%') percent = true;
            if (seenPlaces) closed = true;
            (seenPlaces ? after : before).Append(c);
        }

        if (!seenPlaces) return FormulaValue.FromText(before.ToString()); // no digit places: just the text

        string pattern = places.ToString();
        int dot = pattern.IndexOf('.');
        string integerPattern = dot < 0 ? pattern : pattern[..dot];
        string fractionPattern = dot < 0 ? string.Empty : pattern[(dot + 1)..].Replace(",", "");
        bool grouping = integerPattern.Contains(',');
        int minIntegerDigits = integerPattern.Count(ch => ch == '0');
        int fractionPlaces = fractionPattern.Length;
        int minFractionDigits = fractionPattern.Count(ch => ch == '0');

        double magnitude = Math.Abs(number) * (percent ? 100 : 1);
        string integerDigits, fractionDigits;
        bool isZero;
        if (magnitude < 7.9e27)
        {
            decimal rounded = Math.Round((decimal)magnitude, Math.Min(fractionPlaces, 28), MidpointRounding.AwayFromZero);
            isZero = rounded == 0;
            decimal whole = Math.Truncate(rounded);
            integerDigits = whole.ToString("0", CultureInfo.InvariantCulture);
            fractionDigits = fractionPlaces == 0
                ? string.Empty
                : (rounded - whole).ToString("F" + Math.Min(fractionPlaces, 28), CultureInfo.InvariantCulture)[2..];
        }
        else
        {
            // Too big for decimal: keep 15 significant digits and zeros after them, like a spreadsheet.
            string scientific = magnitude.ToString("E14", CultureInfo.InvariantCulture); // 1.00000000000000E+030
            int e = scientific.IndexOf('E');
            string digits = scientific[..e].Replace(".", "");
            int exponent = int.Parse(scientific[(e + 1)..], CultureInfo.InvariantCulture);
            integerDigits = digits.PadRight(exponent + 1, '0');
            fractionDigits = new string('0', fractionPlaces);
            isZero = false;
        }

        while (fractionDigits.Length > minFractionDigits && fractionDigits.EndsWith('0'))
            fractionDigits = fractionDigits[..^1];

        if (integerDigits == "0" && minIntegerDigits == 0) integerDigits = string.Empty;
        if (integerDigits.Length < minIntegerDigits) integerDigits = integerDigits.PadLeft(minIntegerDigits, '0');
        if (grouping && integerDigits.Length > 3)
        {
            var grouped = new StringBuilder();
            for (int i = 0; i < integerDigits.Length; i++)
            {
                if (i > 0 && (integerDigits.Length - i) % 3 == 0) grouped.Append(',');
                grouped.Append(integerDigits[i]);
            }
            integerDigits = grouped.ToString();
        }

        string numberText = integerDigits + (dot >= 0 ? "." + fractionDigits : string.Empty);
        string sign = autoMinus && !isZero ? "-" : string.Empty;
        return FormulaValue.FromText(sign + before + numberText + after);
    }

    private static bool HasPlaceAhead(string section, int from)
    {
        for (int i = from; i < section.Length; i++)
            if (section[i] is '0' or '#' or '?') return true;
        return false;
    }

    // ── dates and times ─────────────────────────────────────────────────

    private enum Kind { Literal, Year, Month, Day, Hour, MonthOrMinute, Second, AmPm }

    private readonly record struct Token(Kind Kind, string Text);

    private static FormulaValue FormatDate(string section, double serial)
    {
        DateTime date;
        try { date = FormulaDates.ToDateTime(serial); }
        catch (ArgumentOutOfRangeException) { return FormulaValue.Error(FormulaErrors.Num, "The date is out of range"); }

        var tokens = Tokenize(section);

        // "m" means minutes when it follows hours or precedes seconds, otherwise the month.
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind != Kind.MonthOrMinute) continue;
            bool afterHour = Previous(tokens, i) == Kind.Hour;
            bool beforeSecond = Next(tokens, i) == Kind.Second;
            tokens[i] = tokens[i] with { Kind = afterHour || beforeSecond ? Kind.Second : Kind.Month };
            if (afterHour || beforeSecond) tokens[i] = tokens[i] with { Text = "\u0001" + tokens[i].Text }; // marks a minute
        }

        bool twelveHour = tokens.Any(t => t.Kind == Kind.AmPm);
        var names = CultureInfo.InvariantCulture.DateTimeFormat;
        var sb = new StringBuilder();

        foreach (var token in tokens)
        {
            string t = token.Text;
            switch (token.Kind)
            {
                case Kind.Literal: sb.Append(t); break;
                case Kind.Year: sb.Append(t.Length >= 3 ? date.Year.ToString("0000") : (date.Year % 100).ToString("00")); break;
                case Kind.Month:
                    sb.Append(t.Length switch
                    {
                        1 => date.Month.ToString(),
                        2 => date.Month.ToString("00"),
                        3 => names.GetAbbreviatedMonthName(date.Month),
                        4 => names.GetMonthName(date.Month),
                        _ => names.GetMonthName(date.Month)[..1]
                    });
                    break;
                case Kind.Day:
                    sb.Append(t.Length switch
                    {
                        1 => date.Day.ToString(),
                        2 => date.Day.ToString("00"),
                        3 => names.GetAbbreviatedDayName(date.DayOfWeek),
                        _ => names.GetDayName(date.DayOfWeek)
                    });
                    break;
                case Kind.Hour:
                {
                    int hour = twelveHour ? (date.Hour % 12 == 0 ? 12 : date.Hour % 12) : date.Hour;
                    sb.Append(t.Length >= 2 ? hour.ToString("00") : hour.ToString());
                    break;
                }
                case Kind.Second:
                    if (t.StartsWith('\u0001')) sb.Append(t.Length > 2 ? date.Minute.ToString("00") : date.Minute.ToString());
                    else sb.Append(t.Length >= 2 ? date.Second.ToString("00") : date.Second.ToString());
                    break;
                case Kind.AmPm:
                    bool pm = date.Hour >= 12;
                    sb.Append(t.Length == 5 ? (pm ? "PM" : "AM") : (pm ? "P" : "A")); // "AM/PM" or "A/P"
                    break;
            }
        }
        return FormulaValue.FromText(sb.ToString());
    }

    private static Kind? Previous(List<Token> tokens, int index)
    {
        for (int i = index - 1; i >= 0; i--)
            if (tokens[i].Kind != Kind.Literal) return tokens[i].Kind;
        return null;
    }

    private static Kind? Next(List<Token> tokens, int index)
    {
        for (int i = index + 1; i < tokens.Count; i++)
            if (tokens[i].Kind != Kind.Literal) return tokens[i].Kind;
        return null;
    }

    private static List<Token> Tokenize(string section)
    {
        var tokens = new List<Token>();
        var literal = new StringBuilder();
        void Flush()
        {
            if (literal.Length == 0) return;
            tokens.Add(new Token(Kind.Literal, literal.ToString()));
            literal.Clear();
        }

        for (int i = 0; i < section.Length; i++)
        {
            char c = section[i];
            char lower = char.ToLowerInvariant(c);

            if (c == '"')
            {
                int end = section.IndexOf('"', i + 1);
                literal.Append(end < 0 ? section[(i + 1)..] : section.Substring(i + 1, end - i - 1));
                i = end < 0 ? section.Length : end;
                continue;
            }
            if (c == '\\' && i + 1 < section.Length) { literal.Append(section[++i]); continue; }

            if (lower is 'a' && (Match(section, i, "AM/PM") || Match(section, i, "A/P")))
            {
                Flush();
                string text = Match(section, i, "AM/PM") ? "AM/PM" : "A/P";
                tokens.Add(new Token(Kind.AmPm, text));
                i += text.Length - 1;
                continue;
            }

            Kind? kind = lower switch
            {
                'y' => Kind.Year, 'd' => Kind.Day, 'h' => Kind.Hour, 's' => Kind.Second, 'm' => Kind.MonthOrMinute, _ => null
            };
            if (kind == null) { literal.Append(c); continue; }

            int run = 1;
            while (i + run < section.Length && char.ToLowerInvariant(section[i + run]) == lower) run++;
            Flush();
            tokens.Add(new Token(kind.Value, new string(lower, run)));
            i += run - 1;
        }
        Flush();
        return tokens;
    }

    private static bool Match(string text, int index, string what) =>
        string.Compare(text, index, what, 0, what.Length, StringComparison.OrdinalIgnoreCase) == 0;
}
