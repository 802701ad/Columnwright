using System.Text;

namespace Exceler;

/// <summary>
/// What a cell holding <c>SQL(...)</c> produces: a statement waiting to be run. Calculating a formula never runs
/// anything; the statement only runs when the user asks for it (see <c>SqlExecution</c>).
/// </summary>
/// <param name="Text">The statement, with a '?' for each parameter.</param>
/// <param name="Parameters">The values to bind, in order: null (blank), long, double or string.</param>
/// <param name="Step">Statements with a lower step run first.</param>
internal sealed record SqlStatement(string Text, IReadOnlyList<object?> Parameters, int Step)
{
    public const string FunctionName = "SQL";
    public const string StepKeyword = "STEP";

    /// <summary>What the cell shows.</summary>
    public string Preview
    {
        get
        {
            var text = new StringBuilder($"SQL step {Step}: ").Append(FunctionCatalog.OneLine(Text));
            if (Parameters.Count > 0)
                text.Append("  [").AppendJoin(", ", Parameters.Select(Describe)).Append(']');
            return text.ToString();
        }
    }

    private static string Describe(object? value) => value switch
    {
        null => "blank",
        string s => "'" + s + "'",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!
    };

    /// <summary>
    /// Counts the '?' placeholders, skipping quoted text, quoted names and comments. Returns a description of the
    /// problem if the text is not one statement with plain '?' parameters, otherwise null.
    /// </summary>
    public static string? Check(string sql, out int placeholders)
    {
        placeholders = 0;
        bool ended = false, any = false;

        for (int i = 0; i < sql.Length; i++)
        {
            char c = sql[i];
            char next = i + 1 < sql.Length ? sql[i + 1] : '\0';

            if (c == '-' && next == '-')
            {
                while (i < sql.Length && sql[i] != '\n') i++;
                continue;
            }
            if (c == '/' && next == '*')
            {
                int close = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? sql.Length : close + 1;
                continue;
            }
            if (char.IsWhiteSpace(c)) continue;
            if (c == ';') { ended = true; continue; }
            if (ended) return "SQL() takes one statement; put a second one in another cell";
            any = true;

            if (c is '\'' or '"' or '`' or '[')
            {
                // a doubled closing quote reads as two quoted pieces side by side, which skips the same characters
                int close = sql.IndexOf(c == '[' ? ']' : c, i + 1);
                i = close < 0 ? sql.Length : close;
                continue;
            }
            if (c == '?')
            {
                if (char.IsAsciiDigit(next)) return "Use plain ? parameters, not numbered ones";
                placeholders++;
            }
        }
        return any ? null : "SQL() was given no statement";
    }
}
