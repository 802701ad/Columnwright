using System.Globalization;
using System.Text;

namespace Columnwright;

/// <summary>A query made by <c>SQL(...)</c>: the statement and the values for its '?' placeholders.</summary>
/// <param name="Parameters">The values to bind, in order: null (blank), long, double or string.</param>
/// <param name="Step">Queries with a lower step run first.</param>
internal sealed record SqlStatement(string Text, IReadOnlyList<object?> Parameters, int Step)
{
    public const string FunctionName = "SQL";
    public const string StepKeyword = "STEP";

    /// <summary>Equal for two cells asking the same thing at the same step, so it is asked once.</summary>
    public string Key
    {
        get
        {
            var key = new StringBuilder().Append(Step).Append('\u0001').Append(Text);
            foreach (var value in Parameters)
                key.Append('\u0001').Append(value?.GetType().Name).Append(':')
                   .Append(Convert.ToString(value, CultureInfo.InvariantCulture));
            return key.ToString();
        }
    }

    /// <summary>The query on one line, with its values, for messages.</summary>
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
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!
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

/// <summary>
/// The answers to the queries of a set of tables. Calculating a formula never runs a query: it takes the answer from
/// here, or notes that the query is waiting. Nothing here is saved; only <c>SqlExecution</c> fills it in.
/// </summary>
internal sealed class SqlResults
{
    private readonly Dictionary<string, FormulaValue> _answers = new(StringComparer.Ordinal);

    /// <summary>The queries calculations have asked for and found no answer to.</summary>
    public Dictionary<string, SqlStatement> Waiting { get; } = new(StringComparer.Ordinal);

    public FormulaValue Ask(SqlStatement statement)
    {
        string key = statement.Key;
        if (_answers.TryGetValue(key, out var answer)) return answer;

        Waiting.TryAdd(key, statement);
        return FormulaValue.Error(FormulaErrors.SqlWaiting,
            $"Not run yet: choose Data > Run SQL (F9). {statement.Preview}");
    }

    public void Answer(SqlStatement statement, FormulaValue value) => _answers[statement.Key] = value;

    public void Clear()
    {
        _answers.Clear();
        Waiting.Clear();
    }
}