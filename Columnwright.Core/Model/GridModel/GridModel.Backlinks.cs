namespace Columnwright;

/// <summary>The rows at the other end of a "rows that link here" cell.</summary>
internal sealed record Backlinks(GridModel? Table, IReadOnlyList<int> Rows, string? Problem = null);

// The other end of a link.
//
// A column can list the rows of a table whose link column leads to this row. Nothing is stored in it: the links are
// recorded only where they are made, so the two ends cannot disagree. Its value is the linking rows' IDs (formulas see
// IDs, as with a link); what it shows is their names.
public sealed partial class GridModel
{
    internal bool IsBacklinks(int column) => _columns[column].Format?.IsBacklinks == true;

    /// <summary>The rows that link to this one through the table and column a backlinks column names.</summary>
    internal Backlinks FindBacklinks(int row, int column)
    {
        var none = Array.Empty<int>();
        if (_columns[column].Format is not { IsBacklinks: true } format) return new Backlinks(null, none);

        var (tableName, columnName) = format.BacklinkParts;
        var source = Links.Tables.FirstOrDefault(t => string.Equals(t.TableName, tableName, StringComparison.OrdinalIgnoreCase));
        int link = source?.ResolveColumn(columnName) ?? -1;
        if (source == null || link < 0 || source.LinkTarget(link) != this)
            return new Backlinks(null, none, $"There is no column '{columnName}' in '{tableName}' that links here.");

        int id = IdColumn;
        string value = id < 0 ? string.Empty : _rows[row][id].Trim();
        return value.Length == 0 ? new Backlinks(source, none) : new Backlinks(source, Links.RowsLinking(source, link, value));
    }

    /// <summary>What formulas, SQL and saving-as-values see: the IDs of the linking rows.</summary>
    private string BacklinkValue(int row, int column)
    {
        var found = FindBacklinks(row, column);
        if (found.Table is not { } table || table.IdColumn < 0) return string.Empty;
        int id = table.IdColumn;
        return string.Join(", ", found.Rows.Select(r => table._rows[r][id]).Where(v => v.Length > 0));
    }

    /// <summary>What the cell shows: the linking rows' names.</summary>
    internal string BacklinkText(int row, int column)
    {
        var found = FindBacklinks(row, column);
        if (found.Problem != null) return HasData(row) ? "(no such link)" : string.Empty;
        if (found.Table is not { } table) return string.Empty;
        int via = table.ResolveColumn(_columns[column].Format!.BacklinkParts.Column);
        return string.Join(", ", found.Rows.Select(r => table.RowTitle(r, via)));
    }

    /// <summary>
    /// What to call a row in a list: its Name, or in a table without one, the first thing it holds apart from its ID and
    /// the link being followed.
    /// </summary>
    internal string RowTitle(int row, int skipColumn = -1)
    {
        int name = NameColumn, id = IdColumn;
        var columns = name >= 0
            ? new[] { name }
            : Enumerable.Range(0, ColumnCount).Where(c => c != id && c != skipColumn && !IsBacklinks(c));
        foreach (int c in columns)
        {
            string text = GetDisplay(row, c);
            if (text.Length > 0) return text.Replace('\n', ' ');
        }
        return $"row {row + 1}";
    }
}
