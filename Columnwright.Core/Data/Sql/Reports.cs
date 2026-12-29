using System.Data;
using System.Data.SQLite;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>A saved query: one script, whose statements run in order.</summary>
internal sealed record SavedReport(string Name, string Description, string Sql)
{
    /// <summary>Its row in the Reports table.</summary>
    public int Row { get; init; } = -1;
}

/// <summary>One result set of a report, with the chart asked for above its statement, if one was.</summary>
internal sealed record ReportResult(string Title, DataTable Data, ChartData? Chart = null)
{
    /// <summary>Which of the statements gave it, as <see cref="Reports.Split"/> counts them.</summary>
    public int Statement { get; init; }
}

/// <summary>What a report gave. After an error, <see cref="Results"/> holds what ran before it.</summary>
internal sealed record ReportRun(IReadOnlyList<ReportResult> Results, string? Error);

/// <summary>
/// Saved reports. They are the rows of an ordinary table called <c>Reports</c> (columns <c>Name</c>, <c>Description</c>
/// and <c>SQL</c>), shared by the whole file and saved and edited like any other table, as the Library is.
/// </summary>
internal static partial class Reports
{
    public const string TableName = "Reports";
    public const string NameColumn = "Name";
    public const string DescriptionColumn = "Description";
    public const string SqlColumn = "SQL";

    /// <summary>The line in the Query with SQL window's starter text after which the user's own query begins.</summary>
    public const string StarterMarker = "-- Starter query (replace it with your own, or ask AI above):";

    public static bool IsReports(string tableName) =>
        string.Equals(tableName.Trim(), TableName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a table has the columns reports need.</summary>
    public static bool CanHold(GridModel model) => FindColumn(model, NameColumn) >= 0 && FindColumn(model, SqlColumn) >= 0;

    /// <summary>The saved reports: rows with both a name and SQL.</summary>
    public static IReadOnlyList<SavedReport> Read(IReadOnlyList<TableEntry> tables)
    {
        var model = tables.FirstOrDefault(t => IsReports(t.Name))?.Model;
        if (model == null || !CanHold(model)) return Array.Empty<SavedReport>();

        int name = FindColumn(model, NameColumn), sql = FindColumn(model, SqlColumn);
        int description = FindColumn(model, DescriptionColumn);

        var reports = new List<SavedReport>();
        for (int row = 0; row < model.RowCount; row++)
        {
            var report = new SavedReport(model.GetCell(row, name).Trim(),
                description < 0 ? string.Empty : model.GetCell(row, description), model.GetCell(row, sql)) { Row = row };
            if (report.Name.Length > 0 && report.Sql.Trim().Length > 0)
                reports.Add(report);
        }
        return reports;
    }

    /// <summary>
    /// Saves a report in a table for which <see cref="CanHold"/> is true: over the report of the same name if there is
    /// one, else in the first unused row, else in a new row.
    /// </summary>
    public static void Store(GridModel model, string reportName, string sql)
    {
        int name = FindColumn(model, NameColumn), query = FindColumn(model, SqlColumn);

        int row = Enumerable.Range(0, model.RowCount).FirstOrDefault(
            r => string.Equals(model.GetCell(r, name).Trim(), reportName, StringComparison.OrdinalIgnoreCase), -1);
        if (row < 0)
            row = Enumerable.Range(0, model.RowCount).FirstOrDefault(
                r => model.GetSource(r, name).Length == 0 && model.GetSource(r, query).Length == 0, -1);
        if (row < 0)
            row = model.AddRow();

        model.SetCell(row, name, Literal(reportName));
        model.SetCell(row, query, Literal(sql));
    }

    // A leading = would make the text a formula; doubling it keeps it as written.
    private static string Literal(string text) => text.StartsWith('=') ? "=" + text : text;

    /// <summary>Puts other SQL in the row of a report. False if its SQL is worked out by a formula, which would be lost.</summary>
    public static bool Replace(GridModel model, SavedReport report, string sql)
    {
        int query = FindColumn(model, SqlColumn);
        if (model.GetSource(report.Row, query) != Literal(report.Sql)) return false;
        model.SetCell(report.Row, query, Literal(sql));
        return true;
    }

    /// <summary>An empty table for reports.</summary>
    public static GridModel CreateTable()
    {
        var model = new GridModel();
        model.AddColumn(NameColumn, 24);
        model.AddColumn(DescriptionColumn, 36);
        model.AddColumn(SqlColumn, 64);
        return model;
    }

    /// <summary>The query in the Query with SQL window's text, without the data dictionary it starts with.</summary>
    public static string WithoutDictionary(string text)
    {
        int marker = text.LastIndexOf(StarterMarker, StringComparison.Ordinal);
        return (marker < 0 ? text : text[(marker + StarterMarker.Length)..]).Trim();
    }

    [GeneratedRegex(@"\GCREATE\s+(TEMP(ORARY)?\s+)?TRIGGER\b", RegexOptions.IgnoreCase)]
    private static partial Regex TriggerStart();

    // nothing but END, and perhaps comments, since the last semicolon
    [GeneratedRegex(@"^(\s|--[^\n]*\n|/\*.*?\*/)*END(\s|--[^\n]*\n|/\*.*?\*/)*$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TriggerEnd();

    /// <summary>
    /// Splits a script at its semicolons (not those in quotes or comments). A statement's title is the last comment on a
    /// line of its own before it, and Start is where its text begins in the script.
    /// </summary>
    public static IReadOnlyList<(string? Title, string Sql, int Start)> Split(string script)
    {
        var statements = new List<(string?, string, int)>();
        int start = 0;
        string? title = null;
        bool hasCode = false, lineIsBlank = true;
        int part = -1; // in a trigger, which has semicolons of its own: where the statement inside it begins

        void End(int end)
        {
            if (hasCode)
            {
                string text = script[start..end].TrimStart();
                statements.Add((title, text.TrimEnd(), end - text.Length));
            }
            start = end;
            part = -1;
            title = null;
            hasCode = false;
        }

        for (int i = 0; i < script.Length; i++)
        {
            char c = script[i];
            char next = i + 1 < script.Length ? script[i + 1] : '\0';
            if (c == '\n') { lineIsBlank = true; continue; }
            if (char.IsWhiteSpace(c)) continue;

            if (c == '-' && next == '-')
            {
                int end = script.IndexOf('\n', i);
                if (end < 0) end = script.Length;
                string comment = script[(i + 2)..end].Trim();
                if (lineIsBlank && !hasCode && comment.Length > 0 && !ReportCharts.IsChartLine(comment)) title = comment;
                i = end - 1;
                continue;
            }

            lineIsBlank = false;
            if (c == '/' && next == '*')
            {
                int end = script.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? script.Length : end + 1;
            }
            else if (c == ';')
            {
                if (part >= 0 && !TriggerEnd().IsMatch(script[part..i])) part = i + 1;
                else End(i + 1);
            }
            else
            {
                if (!hasCode && TriggerStart().IsMatch(script, i)) part = i;
                hasCode = true;
                char close = c == '[' ? ']' : c is '\'' or '"' or '`' ? c : '\0';
                if (close == '\0') continue;
                // A doubled quote inside quotes reads here as two quoted pieces side by side, which splits the same.
                int end = script.IndexOf(close, i + 1);
                i = end < 0 ? script.Length : end;
            }
        }
        End(script.Length);
        return statements;
    }

    /// <summary>
    /// Runs a script's statements in order on one connection, which should be a throwaway copy of the data: a later
    /// statement can read a temporary table made by an earlier one. Attaching other database files is refused, so that a
    /// report from someone else's file cannot read or write elsewhere on the disk.
    /// </summary>
    public static ReportRun Run(SQLiteConnection connection, string script)
    {
        SqliteRules.RefuseOtherFiles(connection);

        var results = new List<ReportResult>();
        int statement = -1;
        foreach (var (title, sql, _) in Split(script))
        {
            statement++;
            try
            {
                string? chart = ReportCharts.LineOf(sql);
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                using var reader = command.ExecuteReader();
                do
                {
                    if (reader.FieldCount > 0)
                    {
                        string name = title ?? $"Result {results.Count + 1}";
                        var data = ReadResult(reader);
                        results.Add(new ReportResult(name, data, chart == null ? null : ReportCharts.Build(name, chart, data)) { Statement = statement });
                    }
                }
                while (reader.NextResult());
            }
            catch (Exception ex) when (ex is SQLiteException or InvalidCastException or FormatException or OverflowException)
            {
                return new ReportRun(results, $"{title ?? sql.ReplaceLineEndings(" ")}: {ex.Message.ReplaceLineEndings(" ")}");
            }
        }
        return new ReportRun(results, null);
    }

    /// <summary>The rows of the result a reader is at, with a name of its own for each column.</summary>
    public static DataTable ReadResult(SQLiteDataReader reader)
    {
        var table = new DataTable { Locale = CultureInfo.InvariantCulture };
        for (int column = 0; column < reader.FieldCount; column++)
        {
            string name = reader.GetName(column);
            if (string.IsNullOrEmpty(name)) name = $"Column {column + 1}";
            string unique = name;
            for (int suffix = 2; table.Columns.Contains(unique); suffix++)
                unique = $"{name} ({suffix})";
            table.Columns.Add(unique, typeof(object));
        }

        while (reader.Read())
        {
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            // 15 significant digits, as in the grid, so that a total of 0.1 and 0.2 reads 0.3
            for (int i = 0; i < values.Length; i++)
                if (values[i] is double number)
                    values[i] = double.Parse(number.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            table.Rows.Add(values);
        }
        return table;
    }

    private static string Format(object value) => value switch
    {
        DBNull => string.Empty,
        byte[] bytes => Convert.ToHexString(bytes),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    public static string ToCsv(DataTable data)
    {
        var csv = new StringBuilder();
        csv.Append(CsvExport.Line(data.Columns.Cast<DataColumn>().Select(c => c.ColumnName))).Append("\r\n");
        foreach (DataRow row in data.Rows)
            csv.Append(CsvExport.Line(row.ItemArray.Select(v => Format(v!)))).Append("\r\n");
        return csv.ToString();
    }

    /// <summary>A whole report as one self-contained page that prints well from a browser.</summary>
    public static string ToHtml(SavedReport report, ReportRun run, DateTime generated)
    {
        static string Encode(string text) => WebUtility.HtmlEncode(text);

        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>").AppendLine("<html><head><meta charset=\"utf-8\">");
        html.AppendLine($"<title>{Encode(report.Name)}</title>");
        html.AppendLine("""
            <style>
              body { font: 10pt "Segoe UI", Arial, sans-serif; margin: 2em; }
              h1 { font-size: 16pt; margin-bottom: 0; }
              h2 { font-size: 12pt; margin-top: 1.5em; break-after: avoid; }
              p.note { color: #555; margin: .25em 0; }
              p.error { color: #b92323; }
              table { border-collapse: collapse; }
              thead { display: table-header-group; }
              tr { break-inside: avoid; }
              th, td { border: 1px solid #bbb; padding: 3px 8px; text-align: left; vertical-align: top; white-space: pre-wrap; }
              th { background: #eee; }
              td.number { text-align: right; }
              @media print { body { margin: 0; } }
            </style></head><body>
            """);
        html.AppendLine($"<h1>{Encode(report.Name)}</h1>");
        if (report.Description.Length > 0)
            html.AppendLine($"<p class=\"note\">{Encode(report.Description)}</p>");
        html.AppendLine($"<p class=\"note\">{generated.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}</p>");

        foreach (var (title, data, chart) in run.Results)
        {
            html.AppendLine($"<h2>{Encode(title)}</h2>");
            if (chart != null) html.AppendLine(ChartSvg.Build(chart with { Title = string.Empty }));
            html.Append("<table><thead><tr>");
            foreach (DataColumn column in data.Columns)
                html.Append($"<th>{Encode(column.ColumnName)}</th>");
            html.AppendLine("</tr></thead><tbody>");
            foreach (DataRow row in data.Rows)
            {
                html.Append("<tr>");
                foreach (object? value in row.ItemArray)
                    html.Append(value is long or int or double or decimal ? "<td class=\"number\">" : "<td>")
                        .Append(Encode(Format(value!))).Append("</td>");
                html.AppendLine("</tr>");
            }
            html.AppendLine("</tbody></table>");
        }

        if (run.Error != null)
            html.AppendLine($"<p class=\"error\">This report is incomplete. {Encode(run.Error)}</p>");
        html.AppendLine("</body></html>");
        return html.ToString();
    }

    private static int FindColumn(GridModel model, string header)
    {
        for (int c = 0; c < model.ColumnCount; c++)
            if (string.Equals(model.Columns[c].Header.Trim(), header, StringComparison.OrdinalIgnoreCase))
                return c;
        return -1;
    }
}
