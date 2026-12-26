using System.Text;

namespace Columnwright;

/// <summary>
/// Writes a whole workbook as one piece of text to hand to an AI assistant: every table in the Text view's format, with
/// formula errors, SQL() answers, values and failing validations as comments, preceded by <see cref="AiGuide"/> and followed
/// by the user's request.
/// </summary>
internal static class WorkbookExport
{
    /// <summary>Above this many characters an export is likely to be too big for a chat.</summary>
    public const int LargeExport = 200_000;

    /// <summary>How many rows of each table are written when the user asks for a sample.</summary>
    public const int SampleRows = 50;

    private const string NewLine = "\r\n";

    public static string Build(IReadOnlyList<TableEntry> tables, int maxRows = int.MaxValue, string request = "",
        AiTopics topics = AiTopics.All)
    {
        var sb = new StringBuilder(AiGuide.Build(topics));
        sb.Append(NewLine).Append(NewLine).Append("# Tables: ").Append(string.Join(", ", tables.Select(t => t.Name))).Append(NewLine);

        foreach (var (name, model) in tables)
            AppendTable(sb, name, model, maxRows, topics);

        sb.Append(NewLine).Append("My request:").Append(NewLine);
        if (request.Trim().Length > 0)
            sb.Append(request.Trim().ReplaceLineEndings(NewLine)).Append(NewLine);
        return sb.ToString();
    }

    private static void AppendTable(StringBuilder sb, string name, GridModel model, int maxRows, AiTopics topics)
    {
        void Comment(string text) => sb.Append("# ").Append(OneLine(text)).Append(NewLine);

        sb.Append(NewLine).Append("#=== table: ").Append(name).Append(" ===").Append(NewLine);
        Comment("columns: " + string.Join(", ", model.Columns.Select(c => c.Header)));

        // The library defines the functions everything else uses, so it is never cut short.
        int used = model.UsedRowCount;
        int limit = FunctionLibrary.IsLibrary(name) ? used : Math.Min(used, maxRows);
        if (limit < used)
            Comment($"PARTIAL: only the first {limit:N0} of {used:N0} rows are shown. The others exist and count in formulas.");
        if (used == 0)
            Comment("this table has no filled rows");

        if (model.RowOrder == null && used > 1 && !FunctionLibrary.IsLibrary(name) && !Reports.IsReports(name))
            Comment("no order declared for the rows (set_order)");

        foreach (var value in model.GetValueResults())
            Comment($"value {value.Name} currently gives {(value.Error == null ? value.Display : value.Display + " " + value.Error)}");
        foreach (var failure in model.GetValidationReport().Failures)
            Comment("failing validation: " + failure.Describe());

        // Written here rather than by Serialize, which would give the source as it is, keys and all.
        if (topics.HasFlag(AiTopics.External) && model.External is { } external)
            sb.Append((external with { Source = external.RedactedSource() }).ToToml(NewLine)).Append(NewLine);

        string body = GridTomlSerializer.Serialize(model, limit, (row, column) => Note(model, row, column));
        if (body.Length > 0)
            sb.Append(body).Append(NewLine);
    }

    /// <summary>What a reader of the text can't work out for itself: a formula's error, or what a query answered.</summary>
    private static string? Note(GridModel model, int row, int column)
    {
        if (model.IsBacklinks(column))
        {
            string linked = model.BacklinkText(row, column);
            return linked.Length == 0 ? null : $"{model.Columns[column].Header}: {linked}";
        }
        if (!model.IsFormula(row, column))
        {
            var link = model.DescribeLink(row, column);
            return link.State switch
            {
                LinkState.Ok => $"{model.Columns[column].Header} is {link.Text.Replace('\n', ' ')}",
                LinkState.Broken => $"broken link in {model.Columns[column].Header}: {link.Problem!.Replace('\n', ' ')}",
                _ => null
            };
        }

        string header = model.Columns[column].Header;
        if (model.GetCellError(row, column) is { } error)
            return OneLine($"error in {header}: {model.GetCell(row, column)} {error}");
        if (model.GetEffectiveSource(row, column).Contains("SQL(", StringComparison.OrdinalIgnoreCase))
            return OneLine($"result of {header}: {model.GetCell(row, column)}");
        return null;
    }

    /// <summary>A comment must be one line with no control characters.</summary>
    private static string OneLine(string text) =>
        string.Create(text.Length, text, (chars, source) =>
        {
            for (int i = 0; i < chars.Length; i++)
                chars[i] = char.IsControl(source[i]) ? ' ' : source[i];
        });
}
