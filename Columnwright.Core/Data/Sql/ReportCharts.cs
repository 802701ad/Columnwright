using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>
/// The charts of reports. A comment line above a statement, such as <c>-- chart: column stacked x=Month y=Total</c>, draws
/// its result. Being a comment, it leaves the SQL as it is for any other program.
/// </summary>
internal static partial class ReportCharts
{
    [GeneratedRegex(@"^\s*chart\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex Start();

    // a word, or word=value, where the value is one or more names separated by commas, each quoted if it has spaces
    [GeneratedRegex("""(?<key>\w+)(?:\s*=\s*(?<values>(?:"(?:[^"]|"")*"|[^\s,"]+)(?:\s*,\s*(?:"(?:[^"]|"")*"|[^\s,"]+))*))?""")]
    private static partial Regex Setting();

    [GeneratedRegex("""
        "(?:[^"]|"")*"|[^\s,"]+
        """)]
    private static partial Regex Name();

    [GeneratedRegex(@"^\w+$")]
    private static partial Regex Plain();

    public static bool IsChartLine(string comment) => Start().IsMatch(comment);

    /// <summary>What follows "chart:" in the comments that a statement begins with, or null.</summary>
    public static string? LineOf(string statement)
    {
        string? found = null;
        foreach (string line in statement.Split('\n'))
        {
            string text = line.Trim();
            if (text.Length == 0) continue;
            if (!text.StartsWith("--", StringComparison.Ordinal)) break;
            if (Start().Match(text[2..]) is { Success: true } match) found = text[(2 + match.Length)..].Trim();
        }
        return found;
    }

    /// <summary>The settings a chart line gives. X and Y are empty where it leaves them to <see cref="Resolve"/>.</summary>
    public static (ChartDefinition Chart, string? Problem) Parse(string line)
    {
        var chart = new ChartDefinition();
        foreach (Match match in Setting().Matches(line))
        {
            string key = match.Groups["key"].Value.ToLowerInvariant();
            var values = Name().Matches(match.Groups["values"].Value).Select(m => Unquoted(m.Value)).Where(v => v.Length > 0).ToList();
            if (values.Count == 0)
            {
                if (key == "stacked") chart = chart with { Stacked = true };
                else if (ChartDefinition.Types.Contains(key)) chart = chart with { Type = key };
                else return (chart, $"A chart line can't say '{key}'. Start it with {string.Join(", ", ChartDefinition.Types)}.");
                continue;
            }
            switch (key)
            {
                case "x": chart = chart with { X = values[0] }; break;
                case "y": chart = chart with { Y = values }; break;
                case "split": chart = chart with { Split = values[0] }; break;
                case "total" when ChartDefinition.Totals.Contains(values[0]): chart = chart with { Total = values[0] }; break;
                default: return (chart, $"A chart line can't say '{key}={values[0]}'. It takes x, y, split and total.");
            }
        }
        return (chart, null);
    }

    /// <summary>What follows "chart:" to get a chart; <see cref="Parse"/> reads it back.</summary>
    public static string Write(ChartDefinition chart)
    {
        var parts = new List<string> { chart.Type };
        if (chart.Stacked) parts.Add("stacked");
        if (chart.X.Length > 0) parts.Add("x=" + Quoted(chart.X));
        if (chart.Y.Count > 0) parts.Add("y=" + string.Join(",", chart.Y.Select(Quoted)));
        if (chart.Split.Length > 0) parts.Add("split=" + Quoted(chart.Split));
        if (chart.Total != "sum") parts.Add("total=" + chart.Total);
        return string.Join(' ', parts);
    }

    private static string Quoted(string name) => Plain().IsMatch(name) ? name : $"\"{name.Replace("\"", "\"\"")}\"";

    private static string Unquoted(string name) => name.StartsWith('"') ? name[1..^1].Replace("\"\"", "\"") : name;

    /// <summary>
    /// A script with the chart line of one statement (counted as <see cref="Reports.Split"/> does) replaced, added just
    /// above the statement's code, or taken out if <paramref name="line"/> is null.
    /// </summary>
    public static string Put(string script, int statement, string? line)
    {
        int at = Reports.Split(script)[statement].Start;
        string newLine = script.Contains('\n') && !script.Contains("\r\n") ? "\n" : "\r\n";
        // Indentation belongs to the statement; anything else before it on the line is the end of another one.
        int lineStart = at == 0 ? 0 : script.LastIndexOf('\n', at - 1) + 1;
        bool ownLine = string.IsNullOrWhiteSpace(script[lineStart..at]);
        int start = ownLine ? lineStart : at;

        // The comment lines it begins with, less any chart line; the same lines as LineOf looks at.
        var head = new List<string>();
        int code = start, put = -1;
        while (code < script.Length)
        {
            int end = script.IndexOf('\n', code);
            end = end < 0 ? script.Length : end + 1;
            string text = script[code..end].Trim();
            if (text.Length > 0 && !text.StartsWith("--", StringComparison.Ordinal)) break;
            if (text.Length > 0 && IsChartLine(text[2..])) put = head.Count;
            else head.Add(script[code..end]);
            code = end;
        }
        if (line != null)
            head.Insert(put < 0 ? head.Count : put, (ownLine || head.Count > 0 && put != 0 ? "" : newLine) + $"-- chart: {line}{newLine}");
        return script[..start] + string.Concat(head) + script[code..];
    }

    /// <summary>Whether a column can be named in a chart line, which is a single line.</summary>
    public static bool CanName(string column) => !column.Contains('\n') && !column.Contains('\r');

    /// <summary>The columns that hold only numbers, and blanks.</summary>
    public static IReadOnlyList<string> NumberColumns(DataTable data) =>
        Enumerable.Range(0, data.Columns.Count).Where(c => IsNumbers(data, c)).Select(c => data.Columns[c].ColumnName).ToList();

    /// <summary>A chart to start from: a line for dates, else columns; the rows are counted if there are no numbers.</summary>
    public static ChartDefinition Suggest(DataTable data)
    {
        string x = data.Columns.Cast<DataColumn>().Select(c => c.ColumnName).FirstOrDefault(CanName) ?? string.Empty;
        if (x.Length == 0) return new ChartDefinition();

        var chart = Resolve(new ChartDefinition { X = x }, data);
        var filled = data.Rows.Cast<DataRow>().Select(r => Text(r[x])).Where(t => t.Length > 0).ToList();
        bool dates = filled.Count > 0 && filled.All(t => ChartX.Of(t, t).IsDate);
        return chart with
        {
            Type = dates ? "line" : "column",
            Y = chart.Y.Where(CanName).ToList(),
            Total = chart.Y.Count == 0 ? "count" : "sum"
        };
    }

    /// <summary>
    /// The chart with the columns it leaves open filled in: the first column goes along the bottom, and every other column
    /// of numbers is a series (only the first, if the chart is split). Columns that don't exist are left as they are.
    /// </summary>
    public static ChartDefinition Resolve(ChartDefinition chart, DataTable data)
    {
        string Actual(string name) => data.Columns.Contains(name) ? data.Columns[name]!.ColumnName : name;

        string x = chart.X.Length > 0 ? Actual(chart.X) : data.Columns.Count > 0 ? data.Columns[0].ColumnName : string.Empty;
        string split = Actual(chart.Split);
        IReadOnlyList<string> y = chart.Y.Count > 0
            ? chart.Y.Select(Actual).ToList()
            : NumberColumns(data).Where(n => n != x && n != split).Take(split.Length > 0 ? 1 : int.MaxValue).ToList();
        return chart with { X = x, Y = y, Split = split };
    }

    /// <summary>The chart that a line asks for. See <see cref="Resolve"/> for what it may leave out.</summary>
    public static ChartData Build(string title, string line, DataTable data)
    {
        var (chart, problem) = Parse(line);
        return problem != null ? ChartData.Failed(title, problem) : Build(title, chart, data);
    }

    /// <summary>The chart of a result. The rows keep the order the query gave them.</summary>
    public static ChartData Build(string title, ChartDefinition asked, DataTable data)
    {
        if (data.Columns.Count == 0) return ChartData.Failed(title, "The result has no columns.");
        var chart = Resolve(asked, data);
        var missing = chart.Y.Append(chart.X).Append(chart.Split).FirstOrDefault(n => n.Length > 0 && !data.Columns.Contains(n));
        if (missing != null) return ChartData.Failed(title, $"The result has no column called {missing}.");
        if (chart.Y.Count == 0 && chart.Total != "count")
            return ChartData.Failed(title, "The result has no column of numbers to draw.");
        if (chart.Split.Length > 0 && chart.Y.Count > 1)
            return ChartData.Failed(title, "A chart split by a column can draw only one column of values.");

        int across = data.Columns[chart.X]!.Ordinal;
        int by = chart.Split.Length > 0 ? data.Columns[chart.Split]!.Ordinal : -1;
        var measured = chart.Y.Select(n => data.Columns[n]!.Ordinal).ToList();
        var rows = new List<ChartRow>();
        for (int r = 0; r < data.Rows.Count; r++)
        {
            var row = data.Rows[r];
            var numbers = measured.Count == 0 ? new double?[] { 1 }
                : measured.Select(c => chart.Total == "count" ? (row[c] is DBNull ? null : 1) : Number(row[c])).ToArray();
            string across_ = Text(row[across]);
            rows.Add(new ChartRow(r, ChartX.Of(across_, across_), by < 0 ? string.Empty : Text(row[by]), numbers));
        }

        return ChartBuilder.Build(title, chart, rows, chart.Y.Count == 0 ? new List<string> { "Rows" } : chart.Y,
            keepOrder: chart.Type != "scatter", Array.Empty<string>());
    }
    private static string Text(object value) =>
        value is DBNull ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

    private static double? Number(object value) =>
        value is not DBNull && double.TryParse(Text(value), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? number : null;

    private static bool IsNumbers(DataTable data, int column)
    {
        var filled = data.Rows.Cast<DataRow>().Select(r => r[column]).Where(v => Text(v).Length > 0).ToList();
        return filled.Count > 0 && filled.All(v => Number(v) != null);
    }
}
