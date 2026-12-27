using System.Text;

namespace Columnwright;

/// <summary>A table as a CSV file, for a spreadsheet or another program.</summary>
internal static class CsvExport
{
    /// <summary>With a byte-order mark, so that Excel reads it as UTF-8.</summary>
    public static readonly Encoding FileEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    /// <summary>
    /// The column names and every row that holds something, in the table's own order whatever the grid is sorted or filtered
    /// by. Cells give what copying them does: results rather than formulas, the names of linked rows rather than their IDs,
    /// and dates and amounts as they are stored, which other programs can read.
    /// </summary>
    /// <returns>The text, how many rows it has, and how many cells show an error.</returns>
    public static (string Csv, int Rows, int Errors) Build(GridModel model)
    {
        var columns = Enumerable.Range(0, model.ColumnCount).ToList();
        var csv = new StringBuilder();
        void Add(IEnumerable<string> cells) => csv.Append(Line(cells)).Append("\r\n");

        Add(model.Columns.Select(c => c.Header));
        int rows = 0, errors = 0;
        for (int r = 0; r < model.RowCount; r++)
        {
            if (model.IsBlankRow(r)) continue;
            rows++;
            errors += columns.Count(c => model.GetCellError(r, c) != null);
            Add(columns.Select(c => model.CopiedText(r, c)));
        }
        return (csv.ToString(), rows, errors);
    }

    /// <summary>One line of CSV, without its end.</summary>
    public static string Line(IEnumerable<string> cells) => string.Join(",", cells.Select(Field));

    private static string Field(string text) =>
        text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 || text != text.Trim()
            ? $"\"{text.Replace("\"", "\"\"")}\""
            : text;
}
