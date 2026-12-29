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
    [GeneratedRegex("""(?<key>\w+)(?:\s*=\s*(?<values>(?:"[^"]*"|[^\s,"]+)(?:\s*,\s*(?:"[^"]*"|[^\s,"]+))*))?""")]
    private static partial Regex Setting();

    [GeneratedRegex("""
        "[^"]*"|[^\s,"]+
        """)]
    private static partial Regex Name();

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

    /// <summary>
    /// The chart of a result. By default the first column goes along the bottom and every column of numbers after it is a
    /// series; the rows keep the order the query gave them.
    /// </summary>
    public static ChartData Build(string title, string line, DataTable data)
    {
        string type = "column", x = string.Empty, split = string.Empty, total = "sum";
        bool stacked = false;
        var y = new List<string>();
        foreach (Match match in Setting().Matches(line))
        {
            string key = match.Groups["key"].Value.ToLowerInvariant();
            var values = Name().Matches(match.Groups["values"].Value).Select(m => m.Value.Trim('"')).ToList();
            if (values.Count == 0)
            {
                if (key == "stacked") stacked = true;
                else if (ChartDefinition.Types.Contains(key)) type = key;
                else return ChartData.Failed(title, $"A chart line can't say '{key}'. Start it with {string.Join(", ", ChartDefinition.Types)}.");
                continue;
            }
            switch (key)
            {
                case "x": x = values[0]; break;
                case "y": y = values; break;
                case "split": split = values[0]; break;
                case "total" when ChartDefinition.Totals.Contains(values[0]): total = values[0]; break;
                default: return ChartData.Failed(title, $"A chart line can't say '{key}={values[0]}'. It takes x, y, split and total.");
            }
        }

        if (data.Columns.Count == 0) return ChartData.Failed(title, "The result has no columns.");
        var missing = y.Append(x).Append(split).FirstOrDefault(n => n.Length > 0 && !data.Columns.Contains(n));
        if (missing != null) return ChartData.Failed(title, $"The result has no column called {missing}.");

        int across = x.Length > 0 ? data.Columns[x]!.Ordinal : 0;
        int by = split.Length > 0 ? data.Columns[split]!.Ordinal : -1;
        var measured = y.Select(n => data.Columns[n]!.Ordinal).ToList();
        if (measured.Count == 0)
        {
            measured = Enumerable.Range(0, data.Columns.Count)
                .Where(c => c != across && c != by && IsNumbers(data, c))
                .ToList();
            if (by >= 0) measured = measured.Take(1).ToList();
        }
        if (measured.Count == 0 && total != "count")
            return ChartData.Failed(title, "The result has no column of numbers to draw.");
        if (by >= 0 && measured.Count > 1) return ChartData.Failed(title, "A chart split by a column can draw only one column of values.");

        var rows = new List<ChartRow>();
        for (int r = 0; r < data.Rows.Count; r++)
        {
            var row = data.Rows[r];
            var numbers = measured.Count == 0 ? new double?[] { 1 }
                : measured.Select(c => total == "count" ? (row[c] is DBNull ? null : 1) : Number(row[c])).ToArray();
            string across_ = Text(row[across]);
            rows.Add(new ChartRow(r, ChartX.Of(across_, across_), by < 0 ? string.Empty : Text(row[by]), numbers));
        }

        var names = measured.Select(c => data.Columns[c].ColumnName).ToList();
        var chart = new ChartDefinition
        {
            Type = type, X = data.Columns[across].ColumnName, Y = names, Total = total, Stacked = stacked,
            Split = by < 0 ? string.Empty : data.Columns[by].ColumnName
        };
        return ChartBuilder.Build(title, chart, rows, names.Count == 0 ? new List<string> { "Rows" } : names,
            keepOrder: type != "scatter", Array.Empty<string>());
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
