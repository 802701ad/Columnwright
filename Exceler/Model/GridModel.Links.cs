namespace Exceler;

/// <summary>Whether a cell of a link column leads anywhere.</summary>
internal enum LinkState { None, Ok, Broken }

/// <summary>What a link cell shows, and why it is broken if it is.</summary>
internal readonly record struct LinkInfo(LinkState State, string Text, string? Problem = null);

/// <summary>A row that can be linked to: its ID, its name, and a little more to tell equal names apart.</summary>
internal sealed record LinkChoice(string Id, string Name, string Detail);

// Links between tables.
//
// "Name" is a reserved column: it is what a row is called wherever another table links to it. A link column stores the
// ID of a row of one other table (or of its own) and shows that row's Name. Because the ID is what is stored, renaming
// the row renames it everywhere, and formulas can use LookupByID on the cell.
public sealed partial class GridModel
{
    public const string NameColumnName = "Name";

    public static bool IsNameColumn(string header) =>
        string.Equals(header, NameColumnName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The table's Name column, or -1.</summary>
    internal int NameColumn => _columns.FindIndex(c => IsNameColumn(c.Header));

    /// <summary>What the table is called; links are made to this. Set along with the shared functions.</summary>
    internal string TableName { get; set; } = string.Empty;

    /// <summary>The tables that can be linked to: those with a Name column.</summary>
    internal IEnumerable<string> LinkableTables =>
        Links.Tables.Where(t => t.NameColumn >= 0 && t.TableName.Length > 0).Select(t => t.TableName);

    internal bool IsLink(int column) => _columns[column].Format?.IsLink == true;

    /// <summary>The table a link column leads to, or null if the column is not a link or there is no such table.</summary>
    internal GridModel? LinkTarget(int column) =>
        _columns[column].Format is { IsLink: true } format
            ? Links.Tables.FirstOrDefault(t => string.Equals(t.TableName, format.Format, StringComparison.OrdinalIgnoreCase))
            : null;

    /// <summary>The linkable table of that name, or null.</summary>
    internal GridModel? LinkTargetNamed(string name) =>
        Links.Tables.FirstOrDefault(t => string.Equals(t.TableName, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>For a cell of a link column: the name it shows, or why it leads nowhere.</summary>
    internal LinkInfo DescribeLink(int row, int column)
    {
        string value = GetCell(row, column);
        if (!IsLink(column) || value.Length == 0 || GetCellError(row, column) != null)
            return new LinkInfo(LinkState.None, value);

        var items = LinkItems(row, column);
        string text = string.Join(", ", items.Select(i => i.Text));
        return items.FirstOrDefault(i => i.Problem != null).Problem is { } problem
            ? new LinkInfo(LinkState.Broken, text, problem)
            : new LinkInfo(LinkState.Ok, text);
    }

    /// <summary>
    /// The rows a link cell, or the other end of one, can be given. Gives those rows their IDs if they have none yet.
    /// </summary>
    internal List<LinkChoice> LinkChoices(int column, int row = -1)
    {
        var choices = new List<LinkChoice>();
        if (ListedTable(column) is not { } table) return choices;
        bool otherEnd = IsBacklinks(column);
        int name = table.NameColumn;
        if (!otherEnd && name < 0) return choices;

        RowIds.Ensure(table);
        Links.Changed(); // the rows may only just have got their IDs
        int id = table.IdColumn;
        int via = otherEnd ? table.ResolveColumn(_columns[column].Format!.BacklinkParts.Column) : -1;
        var others = Enumerable.Range(0, table.ColumnCount).Where(c => c != name && c != id && c != via).Take(2).ToList();
        string own = row >= 0 ? RowId(row) : string.Empty;
        for (int r = 0; r < table.RowCount; r++)
        {
            // Among several, a row is never offered itself: nobody is their own friend.
            if (table == this && r == row && TakesSeveral(column)) continue;

            string text = !otherEnd ? table.GetDisplay(r, name) : table.IsBlankRow(r) ? string.Empty : table.RowTitle(r, via);
            if (text.Length == 0) continue;

            string detail;
            if (otherEnd && !table.IsMultiLink(via))
            {
                // Choosing a row that already points elsewhere moves it, so say where it is.
                var now = table.LinkItems(r, via);
                detail = now.Count > 0 && !string.Equals(now[0].Id, own, StringComparison.OrdinalIgnoreCase)
                    ? "currently " + now[0].Text
                    : string.Empty;
            }
            else
                detail = string.Join(", ", others.Select(c => table.DescribeLink(r, c).State == LinkState.Ok
                        ? table.DescribeLink(r, c).Text
                        : table.GetDisplay(r, c))
                    .Where(d => d.Length > 0));
            choices.Add(new LinkChoice(table.GetCell(r, id), text, detail.Replace('\n', ' ')));
        }
        return choices;
    }

    /// <summary>
    /// Text on its way into a link cell: the name of exactly one row becomes its ID. Anything else is kept as it is, and
    /// shows as broken if it is not an ID, since guessing would be worse.
    /// </summary>
    internal string ResolveLinkInput(int column, string typed)
    {
        if (!IsLink(column) || typed.Length == 0 || FormulaSyntax.IsFormula(typed)) return typed;
        if (LinkTarget(column) is not { } table) return typed;
        if (IsMultiLink(column))
        {
            var parts = SplitLinks(typed);
            bool allIds = parts.All(p => Links.Find(p) is { Table: { } t } && t == table);
            return string.Join(", ", allIds ? parts.Distinct(StringComparer.OrdinalIgnoreCase) : ParseLinks(column, typed));
        }
        if (Links.Find(typed) is { Table: { } found } && found == table) return typed.Trim();

        var matches = LinkChoices(column)
            .Where(c => string.Equals(c.Name.Trim(), typed.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToList();
        return matches.Count == 1 ? matches[0].Id : typed;
    }

    /// <summary>True if a row can be added to the target just by naming it: its Name is not calculated.</summary>
    internal bool CanAddLinked(int column) =>
        ListedTable(column) is { } table && table.NameColumn >= 0 && table._columns[table.NameColumn].Formula == null;

    /// <summary>Adds a row called <paramref name="name"/> to the table a column links to, and returns its ID.</summary>
    internal string? AddLinkedRow(int column, string name)
    {
        if (!CanAddLinked(column) || string.IsNullOrWhiteSpace(name)) return null;
        var table = ListedTable(column)!;

        // Unused rows at the bottom of a sheet are filled before any are appended.
        int row = table.UsedRowCount;
        if (row == table.RowCount) row = table.AddRow();
        table.SetCell(row, table.NameColumn, name.StartsWith('=') ? "=" + name : name);
        table.ApplyDefaults(row);
        RowIds.Ensure(table);
        Links.Changed();
        return table.GetCell(row, table.IdColumn);
    }

    /// <summary>The link columns, in any table, that lead to this one.</summary>
    internal int CountLinkColumnsHere() =>
        Links.Tables.Sum(t => Enumerable.Range(0, t.ColumnCount).Count(c => t.LinkTarget(c) == this));

    /// <summary>How many link cells, in any table, lead to this row.</summary>
    internal int CountLinksTo(int row)
    {
        int id = IdColumn;
        if (id < 0) return 0;
        string value = GetCell(row, id);
        if (value.Length == 0) return 0;

        int count = 0;
        foreach (var table in Links.Tables)
            for (int c = 0; c < table.ColumnCount; c++)
            {
                if (table.LinkTarget(c) != this) continue;
                for (int r = 0; r < table.RowCount; r++)
                    if ((table != this || r != row) &&
                        Holds(SplitLinks(table.RecordedLinks(r, c)), value))
                        count++;
            }
        return count;
    }

    /// <summary>A table is being renamed: points this one's links at the new name.</summary>
    internal void RetargetLinks(string oldName, string newName)
    {
        for (int c = 0; c < _columns.Count; c++)
        {
            var format = _columns[c].Format;
            if (format is { IsLink: true } && string.Equals(format.Format, oldName, StringComparison.OrdinalIgnoreCase))
                SetColumnFormat(c, format with { Format = newName });
            else if (format is { IsBacklinks: true } &&
                     string.Equals(format.BacklinkParts.Table, oldName, StringComparison.OrdinalIgnoreCase))
                SetColumnFormat(c, ColumnFormat.Backlinks(newName, format.BacklinkParts.Column));
        }
    }

    /// <summary>A column of another table is being renamed: keeps the lists that follow it.</summary>
    private void RenameBacklinkColumn(string table, string oldColumn, string newColumn)
    {
        for (int c = 0; c < _columns.Count; c++)
            if (_columns[c].Format is { IsBacklinks: true } format &&
                string.Equals(format.BacklinkParts.Table, table, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(format.BacklinkParts.Column, oldColumn, StringComparison.OrdinalIgnoreCase))
                SetColumnFormat(c, ColumnFormat.Backlinks(table, newColumn));
    }

    /// <summary>The link columns that lead to this table, as (table, column).</summary>
    internal IEnumerable<(string Table, string Column)> IncomingLinks =>
        Links.Tables.SelectMany(t => Enumerable.Range(0, t.ColumnCount)
            .Where(c => t.LinkTarget(c) == this && !t.IsMutual(c)) // a mutual column is its own other end
            .Select(c => (t.TableName, t.Columns[c].Header)));

    /// <summary>True if some column here already lists the rows linking through that column.</summary>
    internal bool HasBacklinks(string table, string column) =>
        _columns.Any(c => c.Format is { IsBacklinks: true } f &&
            string.Equals(f.BacklinkParts.Table, table, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(f.BacklinkParts.Column, column, StringComparison.OrdinalIgnoreCase));
}
