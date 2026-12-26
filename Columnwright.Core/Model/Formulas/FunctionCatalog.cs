using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>One parameter of a function, as shown in its usage line.</summary>
internal sealed record ParameterInfo(string Name, bool Optional = false, bool Repeats = false);

/// <summary>
/// What a user needs to know about a function: how to call it, what it does, and an example that works.
/// This is the single source for signature help, error messages and the sample "Function reference" sheet.
/// </summary>
/// <param name="Example">A formula (starting with '='). Analytic examples use the Amount, Region and Date columns of the sample Analytics sheet.</param>
internal sealed record FunctionInfo(
    string Name, string Category, IReadOnlyList<ParameterInfo> Parameters, bool AcceptsBy, string Summary, string Example)
{
    /// <summary>The usage line, for example <c>LAG(expr [, n] [, default] [BY key] [ORDER BY key])</c>.</summary>
    public string Signature => FunctionCatalog.FormatSignature(Name, Parameters, AcceptsBy, activeSlot: -1).ToString();
}

/// <summary>A usage line split around the part to emphasise (the argument being typed).</summary>
internal readonly record struct SignatureText(string Before, string Active, string After)
{
    public override string ToString() => Before + Active + After;
}

internal static class FunctionCatalog
{
    private static readonly List<FunctionInfo> Entries = new();
    private static readonly Dictionary<string, FunctionInfo> ByName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every built-in and analytic function, grouped by category in teaching order.</summary>
    public static IReadOnlyList<FunctionInfo> All => Entries;

    public static bool TryGet(string name, out FunctionInfo info) => ByName.TryGetValue(name, out info!);

    private static ParameterInfo P(string name) => new(name);
    private static ParameterInfo Opt(string name) => new(name, Optional: true);
    private static ParameterInfo Many(string name) => new(name, Repeats: true);

    private static void Add(string category, string name, ParameterInfo[] parameters, string summary, string example, bool by = false)
    {
        var info = new FunctionInfo(name, category, parameters, by, summary, example);
        Entries.Add(info);
        ByName.Add(name, info);
    }

    static FunctionCatalog()
    {
        // ── logic ──
        Add("Logic", "IF", new[] { P("condition"), P("then"), Opt("else") },
            "Gives then when the condition is true (not 0), otherwise else (blank if omitted).", "=IF(5 > 3, \"yes\", \"no\")");
        Add("Logic", "IFERROR", new[] { P("value"), P("fallback") },
            "Gives the value, or the fallback when the value is an error.", "=IFERROR(1 / 0, \"n/a\")");
        Add("Logic", "AND", new[] { Many("condition") },
            "1 when every condition is true, otherwise 0.", "=AND(1 < 2, 2 < 3)");
        Add("Logic", "OR", new[] { Many("condition") },
            "1 when any condition is true, otherwise 0.", "=OR(1 > 2, 2 < 3)");
        Add("Logic", "NOT", new[] { P("condition") },
            "1 when the condition is false (0), otherwise 0.", "=NOT(0)");
        Add("Logic", "ISBLANK", new[] { P("value") },
            "1 when the value is blank, otherwise 0.", "=ISBLANK(Notes)");
        Add("Logic", "ISNUMBER", new[] { P("value") },
            "1 when the value is a number, otherwise 0.", "=ISNUMBER(42)");
        Add("Logic", "ISERROR", new[] { P("value") },
            "1 when the value is an error such as #DIV/0!, otherwise 0.", "=ISERROR(1 / 0)");

        // ── math ──
        Add("Math", "ABS", new[] { P("number") }, "The number without its sign.", "=ABS(-3.5)");
        Add("Math", "ROUND", new[] { P("number"), Opt("digits") },
            "Rounds half away from zero to the given decimals; negative digits round to tens, hundreds...", "=ROUND(2.567, 1)");
        Add("Math", "FLOOR", new[] { P("number") }, "Rounds down to the nearest whole number.", "=FLOOR(-3.5)");
        Add("Math", "CEILING", new[] { P("number") }, "Rounds up to the nearest whole number.", "=CEILING(-3.5)");
        Add("Math", "SQRT", new[] { P("number") }, "The square root of a number.", "=SQRT(16)");
        Add("Math", "POWER", new[] { P("base"), P("exponent") }, "The base raised to the exponent.", "=POWER(2, 10)");
        Add("Math", "MOD", new[] { P("number"), P("divisor") },
            "The remainder after division; it takes the sign of the divisor.", "=MOD(-1, 3)");
        Add("Math", "SUM", new[] { Many("number") }, "Adds the numbers given; blanks are skipped. For a whole column, use COLUMN_SUM.", "=SUM(1, 2, 3)");
        Add("Math", "AVERAGE", new[] { Many("number") }, "The average of the numbers given; blanks are skipped. For a whole column, use COLUMN_AVG.", "=AVERAGE(2, 4, 9)");
        Add("Math", "MIN", new[] { Many("number") }, "The smallest of the numbers given; blanks are skipped. For a whole column, use COLUMN_MIN.", "=MIN(3, 1, 2)");
        Add("Math", "MAX", new[] { Many("number") }, "The largest of the numbers given; blanks are skipped. For a whole column, use COLUMN_MAX.", "=MAX(3, 1, 2)");

        // ── text ──
        Add("Text", "LEN", new[] { P("text") }, "The number of characters in the text.", "=LEN(\"hello\")");
        Add("Text", "UPPER", new[] { P("text") }, "Converts text to upper case.", "=UPPER(\"abC\")");
        Add("Text", "LOWER", new[] { P("text") }, "Converts text to lower case.", "=LOWER(\"abC\")");
        Add("Text", "TRIM", new[] { P("text") },
            "Removes leading and trailing spaces and collapses repeated spaces.", "=TRIM(\"  a   b \")");
        Add("Text", "LEFT", new[] { P("text"), Opt("count") },
            "The first characters of the text (1 if count is omitted).", "=LEFT(\"abcdef\", 2)");
        Add("Text", "RIGHT", new[] { P("text"), Opt("count") },
            "The last characters of the text (1 if count is omitted).", "=RIGHT(\"abcdef\", 2)");
        Add("Text", "MID", new[] { P("text"), P("start"), P("count") },
            "count characters starting at position start (the first character is 1).", "=MID(\"abcdef\", 2, 3)");
        Add("Text", "CONCAT", new[] { Many("value") }, "Joins the values into one text.", "=CONCAT(\"a\", 1, \"b\")");
        Add("Text", "VALUE", new[] { P("text") }, "Converts text that looks like a number into a number.", "=VALUE(\"12.5\") + 1");

        // ── more logic ──
        Add("Logic", "IFS", new[] { P("condition"), Many("value") },
            "Takes pairs of condition and value, and gives the value of the first condition that is true.", "=IFS(1 > 2, \"a\", 2 > 1, \"b\")");
        Add("Logic", "SWITCH", new[] { P("expression"), P("value"), Many("result") },
            "Gives the result paired with the value that equals the expression; a last unpaired argument is the default.",
            "=SWITCH(2, 1, \"one\", 2, \"two\", \"other\")");
        Add("Logic", "CHOOSE", new[] { P("index"), Many("value") },
            "The value in position index (the first is 1).", "=CHOOSE(2, \"red\", \"green\", \"blue\")");
        Add("Logic", "ISTEXT", new[] { P("value") }, "1 when the value is text, otherwise 0.", "=ISTEXT(\"abc\")");

        Add("Database", "COUNTBYID", new[] { P("ids") },
            "How many rows a list of linked rows holds. SumByID(ids).Column adds up a column of theirs.", "=COUNTBYID(\"a, b\")");

        // ── more math ──
        Add("Math", "ROUNDUP", new[] { P("number"), Opt("digits") }, "Rounds away from zero to the given decimals.", "=ROUNDUP(2.31, 1)");
        Add("Math", "ROUNDDOWN", new[] { P("number"), Opt("digits") }, "Rounds towards zero to the given decimals.", "=ROUNDDOWN(2.39, 1)");
        Add("Math", "EXP", new[] { P("number") }, "e raised to the number.", "=ROUND(EXP(1), 4)");
        Add("Math", "LN", new[] { P("number") }, "The natural logarithm of a number above 0.", "=ROUND(LN(10), 4)");
        Add("Math", "SIN", new[] { P("angle") }, "The sine of an angle in radians.", "=SIN(0)");
        Add("Math", "COS", new[] { P("angle") }, "The cosine of an angle in radians.", "=COS(0)");
        Add("Math", "ATAN2", new[] { P("x"), P("y") }, "The angle (radians) from the x axis to the point x, y.", "=ROUND(ATAN2(1, 1), 4)");
        Add("Math", "COUNT", new[] { Many("value") }, "How many of the values given are numbers. For a whole column, use COLUMN_COUNT.", "=COUNT(1, \"a\", 2)");
        Add("Math", "COUNTA", new[] { Many("value") }, "How many of the values are not blank.", "=COUNTA(1, \"a\", 2)");
        Add("Math", "PRODUCT", new[] { Many("number") }, "Multiplies the numbers; blanks are skipped.", "=PRODUCT(2, 3, 4)");
        Add("Math", "MEDIAN", new[] { Many("number") }, "The middle one of the numbers; blanks are skipped.", "=MEDIAN(5, 1, 3)");
        Add("Math", "STDEV", new[] { Many("number") }, "The sample standard deviation of the numbers.", "=STDEV(2, 4, 6)");
        Add("Math", "VAR", new[] { Many("number") }, "The sample variance of the numbers.", "=VAR(2, 4, 6)");

        // ── more text ──
        Add("Text", "FIND", new[] { P("find"), P("within"), Opt("start") },
            "The position of one text inside another (the first character is 1), matching capitals.", "=FIND(\"lo\", \"hello\")");
        Add("Text", "SUBSTITUTE", new[] { P("text"), P("old"), P("new"), Opt("instance") },
            "Replaces every occurrence of old with new, or only the given one.", "=SUBSTITUTE(\"a-b-c\", \"-\", \"+\")");
        Add("Text", "REPT", new[] { P("text"), P("times") }, "Repeats the text.", "=REPT(\"ab\", 3)");
        Add("Text", "PROPER", new[] { P("text") }, "Capitalises the first letter of each word.", "=PROPER(\"ada lovelace\")");
        Add("Text", "EXACT", new[] { P("text1"), P("text2") }, "1 when the two texts are identical, capitals included.", "=EXACT(\"a\", \"A\")");
        Add("Text", "CHAR", new[] { P("code") }, "The character with the given code.", "=CHAR(65)");
        Add("Text", "CODE", new[] { P("text") }, "The code of the first character.", "=CODE(\"A\")");
        Add("Text", "URLENCODE", new[] { P("text") }, "The text made safe to put in a web address.", "=URLENCODE(\"a b&c\")");
        Add("Text", "TEXT", new[] { P("value"), P("format") },
            "Shows a number or date in the given format.", "=TEXT(1234.5, \"#,##0.00\")");
        Add("Text", "TEXTJOIN", new[] { P("delimiter"), P("ignore_empty"), Many("value") },
            "Joins the values with the delimiter between them.", "=TEXTJOIN(\", \", 1, \"a\", \"\", \"b\")");

        // ── dates: a date is a serial number, or text such as 2025-01-03 ──
        Add("Date", "DATE", new[] { P("year"), P("month"), P("day") },
            "The serial number of a date.", "=TEXT(DATE(2025, 1, 3), \"yyyy-mm-dd\")");
        Add("Date", "DATEVALUE", new[] { P("date") },
            "The serial number of a date written as text.", "=DATEVALUE(\"2025-01-03\") - DATEVALUE(\"2025-01-01\")");
        Add("Date", "YEAR", new[] { P("date") }, "The year of a date.", "=YEAR(\"2025-05-17\")");
        Add("Date", "MONTH", new[] { P("date") }, "The month of a date, 1 to 12.", "=MONTH(\"2025-05-17\")");
        Add("Date", "DAY", new[] { P("date") }, "The day of the month of a date.", "=DAY(\"2025-05-17\")");
        Add("Date", "WEEKDAY", new[] { P("date"), Opt("type") },
            "The day of the week: Sunday is 1, or Monday is 1 with type 2.", "=WEEKDAY(\"2025-01-03\")");
        Add("Date", "TODAY", Array.Empty<ParameterInfo>(), "The serial number of today's date.", "=TODAY()");

        // ── database ──
        Add("Database", "SQL", new[] { P("query"), new ParameterInfo("value", Optional: true, Repeats: true) },
            "The answer of a SELECT over your tables, with a ? for each value; run by Data > Run SQL, lower STEP first.",
            "=SQL(\"SELECT TOTAL(Qty) FROM Sales WHERE Sku = ?\", \"W-1\" STEP 1)");

        // ── analytic: they look at other rows, and can restart per group with BY ──
        Add("Analytic", "LAG", new[] { P("expr"), Opt("n"), Opt("default") },
            "The value of expr n rows earlier (default 1) in the group; default (blank) when there is none. A column can build on its own earlier rows.",
            "=LAG(Amount, 1, 0)", by: true);
        Add("Analytic", "LEAD", new[] { P("expr"), Opt("n"), Opt("default") },
            "The value of expr n rows later (default 1) in the group; default (blank) when there is none.",
            "=LEAD(Amount, 1, 0)", by: true);
        Add("Analytic", "FIRST", new[] { P("expr") }, "The value of expr on the first row of the group.", "=FIRST(Amount BY Region)", by: true);
        Add("Analytic", "LAST", new[] { P("expr") }, "The value of expr on the last row of the group.", "=LAST(Amount BY Region)", by: true);
        Add("Analytic", "ROW_NUMBER", Array.Empty<ParameterInfo>(),
            "The position of the row within its group, starting at 1.", "=ROW_NUMBER(BY Region)", by: true);
        Add("Analytic", "ROW_COUNT", Array.Empty<ParameterInfo>(),
            "The number of rows in the group.", "=ROW_COUNT(BY Region)", by: true);
        Add("Analytic", "RANK", new[] { P("expr"), Opt("order") },
            "Rank of expr in the group: 1 is the largest (or the smallest when order is 1); ties share a rank.",
            "=RANK(Amount BY Region)", by: true);

        foreach (var (suffix, what) in new[]
        {
            ("SUM", "Running total"), ("AVG", "Running average"), ("MIN", "Smallest so far"),
            ("MAX", "Largest so far"), ("COUNT", "Running count of non-blank values")
        })
            Add("Analytic", "RUNNING_" + suffix, new[] { P("expr") },
                $"{what} of expr, from the first row of the group to this row.", $"=RUNNING_{suffix}(Amount BY Region)", by: true);

        foreach (var (suffix, what) in new[]
        {
            ("SUM", "Sum"), ("AVG", "Average"), ("MIN", "Smallest value"), ("MAX", "Largest value"), ("COUNT", "Count of non-blank values")
        })
            Add("Analytic", "MOVING_" + suffix, new[] { P("expr"), P("window") },
                $"{what} of expr over this row and the window - 1 rows before it in the group.", $"=MOVING_{suffix}(Amount, 3)", by: true);

        foreach (var (suffix, what) in new[]
        {
            ("SUM", "Total"), ("AVG", "Average"), ("MIN", "Smallest value"), ("MAX", "Largest value"), ("COUNT", "Count of non-blank values")
        })
            Add("Analytic", "COLUMN_" + suffix, new[] { P("expr") },
                $"{what} of expr over the whole column (or the group).", $"=COLUMN_{suffix}(Amount BY Region)", by: true);
    }

    // ── usage lines ─────────────────────────────────────────────────────

    /// <summary>
    /// Builds the usage line. <paramref name="activeSlot"/> picks the piece to emphasise: a parameter's index, the number of
    /// parameters for the BY clause, one more for ORDER BY, or -1 for none.
    /// </summary>
    public static SignatureText FormatSignature(string name, IReadOnlyList<ParameterInfo> parameters, bool acceptsBy, int activeSlot)
    {
        var pieces = new List<(string Text, int Slot)> { (name + "(", -1) };
        for (int i = 0; i < parameters.Count; i++)
        {
            var p = parameters[i];
            string text =
                p.Repeats && p.Optional && i > 0 ? " [, " + p.Name + ", ...]" :
                p.Repeats ? (i == 0 ? "" : ", ") + p.Name + ", ..." :
                p.Optional ? (i == 0 ? "[" + p.Name + "]" : " [, " + p.Name + "]") :
                (i == 0 ? "" : ", ") + p.Name;
            pieces.Add((text, i));
        }
        if (acceptsBy) pieces.Add(((parameters.Count == 0 ? "" : " ") + "[BY key]", parameters.Count));
        if (acceptsBy && AnalyticFunctions.TryGet(name, out var analytic) && analytic.FollowsOrder)
            pieces.Add((" [ORDER BY key]", parameters.Count + 1));
        if (name == SqlStatement.FunctionName) pieces.Add((" [STEP n]", parameters.Count));
        pieces.Add((")", -1));

        string before = "", active = "", after = "";
        bool found = false;
        foreach (var (text, slot) in pieces)
        {
            if (!found && slot >= 0 && slot == activeSlot) { active = text; found = true; }
            else if (found) after += text;
            else before += text;
        }
        return new SignatureText(before, active, after);
    }

    /// <summary>The usage line of a built-in or analytic function, or null if there is no such function.</summary>
    public static string? Usage(string name) => TryGet(name, out var info) ? info.Signature : null;

    // ── did you mean ────────────────────────────────────────────────────

    /// <summary>
    /// Names close to a mistyped one: a few edits away, or longer names that start with what was typed.
    /// Very short names get no suggestions, since nearly everything is close to them.
    /// </summary>
    public static IReadOnlyList<string> Suggest(string typed, IEnumerable<string> candidates)
    {
        if (typed.Length < 3) return Array.Empty<string>();
        int allowed = typed.Length <= 4 ? 1 : typed.Length <= 8 ? 2 : 3;

        return candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => (Name: c, Distance: EditDistance(typed, c)))
            .Where(t => t.Distance > 0
                && (t.Distance <= allowed || (t.Name.Length > typed.Length && t.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(t => t.Distance)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .Select(t => t.Name)
            .ToList();
    }

    /// <summary>" Did you mean A, B?" (with a leading space), or an empty string when there is nothing to suggest.</summary>
    public static string DidYouMean(string typed, IEnumerable<string> candidates)
    {
        var suggestions = Suggest(typed, candidates);
        return suggestions.Count == 0 ? string.Empty : " Did you mean " + string.Join(", ", suggestions) + "?";
    }

    /// <summary>Every function name a formula can call: built-in, analytic and the table's own.</summary>
    public static IEnumerable<string> AllNames(FunctionTable custom) =>
        Entries.Select(e => e.Name).Concat(custom.Names);

    /// <summary>Levenshtein distance, ignoring case.</summary>
    private static int EditDistance(string a, string b)
    {
        a = a.ToUpperInvariant();
        b = b.ToUpperInvariant();
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) previous[j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }

    /// <summary>Collapses line breaks and runs of spaces, for showing a definition on one line.</summary>
    public static string OneLine(string text) => Regex.Replace(text.Trim(), @"\s+", " ");
}
