namespace Columnwright;

/// <summary>One linked row as a cell shows it. <see cref="Row"/> is -1 if it leads nowhere.</summary>
internal readonly record struct LinkItem(string Id, string Text, GridModel? Table, int Row, string? Problem = null);

/// <summary>A cell to be written so that a link cell comes to hold what was chosen.</summary>
internal readonly record struct LinkWrite(GridModel Table, int Row, int Column, string Value);

// Cells that hold several links, and editing links from either end.
//
// A link is recorded in one place only: the cell of the column that makes it, as a list of IDs when the column allows
// several. The other end is worked out. That is so both for a "rows that link here" column, and for a column that is the
// same from both ends (Friends), which shows what its own row records together with the rows that record this one.
public sealed partial class GridModel
{
    internal bool IsMultiLink(int column) => _columns[column].Format?.IsMultiLink == true;

    internal bool IsMutual(int column) => _columns[column].Format?.IsMutual == true;

    /// <summary>A link or the other end of one: drawn as chips.</summary>
    internal bool IsChips(int column) => IsLink(column) || IsBacklinks(column);

    /// <summary>The cell's value is worked out from other rows as well as its own.</summary>
    private bool IsSharedList(int column) => IsBacklinks(column) || IsMutual(column);

    /// <summary>Whether the cell can hold more than one row.</summary>
    internal bool TakesSeveral(int column) => IsMultiLink(column) || IsBacklinks(column);

    internal static List<string> SplitLinks(string value) =>
        value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    private static bool Holds(IEnumerable<string> ids, string id) => ids.Contains(id, StringComparer.OrdinalIgnoreCase);

    /// <summary>What a link cell records itself, as opposed to what other rows record about it.</summary>
    internal string RecordedLinks(int row, int column) => IsMutual(column) ? _rows[row][column] : GetCell(row, column);

    private string RowId(int row) => IdColumn is var id && id >= 0 ? _rows[row][id].Trim() : string.Empty;

    private string SharedValue(int row, int column)
    {
        if (IsBacklinks(column)) return BacklinkValue(row, column);

        var ids = SplitLinks(_rows[row][column]);
        string own = RowId(row);
        int idColumn = IdColumn;
        if (own.Length > 0)
            foreach (int other in Links.RowsLinking(this, column, own))
            {
                string id = _rows[other][idColumn].Trim();
                if (id.Length > 0 && !Holds(ids, id)) ids.Add(id);
            }
        ids.RemoveAll(i => string.Equals(i, own, StringComparison.OrdinalIgnoreCase));
        return string.Join(", ", ids);
    }

    /// <summary>The table whose rows a link cell, or its other end, lists.</summary>
    internal GridModel? ListedTable(int column)
    {
        if (!IsBacklinks(column)) return LinkTarget(column);
        var (table, via) = _columns[column].Format!.BacklinkParts;
        var source = LinkTargetNamed(table);
        int link = source?.ResolveColumn(via) ?? -1;
        return source != null && link >= 0 && source.LinkTarget(link) == this ? source : null;
    }

    /// <summary>The rows a cell of a link column, or of the other end of one, shows.</summary>
    internal List<LinkItem> LinkItems(int row, int column)
    {
        var items = new List<LinkItem>();
        if (IsBacklinks(column))
        {
            var found = FindBacklinks(row, column);
            if (found.Table is not { } source) return items;
            int via = source.ResolveColumn(_columns[column].Format!.BacklinkParts.Column);
            foreach (int r in found.Rows)
                items.Add(new LinkItem(source.RowId(r), source.RowTitle(r, via), source, r));
            return items;
        }
        if (!IsLink(column)) return items;

        string value = GetCell(row, column);
        if (value.Length == 0 || GetCellError(row, column) != null) return items;

        string wanted = _columns[column].Format!.Format;
        var table = LinkTarget(column);
        foreach (string id in IsMultiLink(column) ? SplitLinks(value) : new List<string> { value.Trim() })
        {
            string? problem =
                table == null ? $"There is no table '{wanted}'."
                : table.NameColumn < 0 ? $"'{wanted}' has no Name column."
                : null;
            if (problem == null && Links.Find(id) is { Table: { } found } target && found == table)
            {
                string text = table.GetDisplay(target.Row, table.NameColumn);
                items.Add(new LinkItem(id, text.Length > 0 ? text.Replace('\n', ' ') : "(no name)", table, target.Row));
            }
            else
                items.Add(new LinkItem(id, id, null, -1, problem ?? $"No row in {wanted} has the ID '{id}'."));
        }
        return items;
    }

    /// <summary>Text typed or pasted as a list of links, as IDs: each part that names exactly one row becomes its ID.</summary>
    internal List<string> ParseLinks(int column, string text)
    {
        var choices = LinkChoices(column);
        string Resolve(string part)
        {
            if (choices.Any(c => string.Equals(c.Id, part, StringComparison.OrdinalIgnoreCase))) return part;
            var named = choices.Where(c => string.Equals(c.Name.Trim(), part, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            return named.Count == 1 ? named[0].Id : part;
        }

        // A name may itself hold a comma, so the whole text is tried first.
        string whole = text.Trim();
        var parts = whole.Length > 0 && Resolve(whole) != whole ? new List<string> { whole } : SplitLinks(whole);
        return parts.Select(Resolve).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The cells to write so that the cell at (row, column) comes to list <paramref name="ids"/>. For the other end of a
    /// link these are cells of other rows: where those hold one link only, adding a row here moves it from wherever it
    /// pointed before.
    /// </summary>
    internal List<LinkWrite> PlanLinks(int row, int column, IReadOnlyList<string> ids)
    {
        var writes = new List<LinkWrite>();
        if (IsLink(column) && !IsMutual(column))
        {
            writes.Add(new LinkWrite(this, row, column,
                IsMultiLink(column) ? string.Join(", ", ids) : ids.Count > 0 ? ids[^1] : string.Empty));
            return writes;
        }

        if (ListedTable(column) is not { } table) return writes;
        RowIds.Ensure(this);
        RowIds.Ensure(table);
        Links.Changed();
        string own = RowId(row);
        int via = IsBacklinks(column) ? table.ResolveColumn(_columns[column].Format!.BacklinkParts.Column) : column;
        var current = SplitLinks(SharedValue(row, column));

        // Rows that record this one, and are no longer wanted, stop doing so.
        foreach (string id in current.Where(i => !Holds(ids, i)))
        {
            if (Links.Find(id) is not { Table: { } found } target || found != table) continue;
            if (table.IsFormula(target.Row, via)) continue; // a calculated link can't be taken away from here
            var theirs = SplitLinks(table.RecordedLinks(target.Row, via));
            if (!Holds(theirs, own)) continue;
            theirs.RemoveAll(i => string.Equals(i, own, StringComparison.OrdinalIgnoreCase));
            writes.Add(new LinkWrite(table, target.Row, via, string.Join(", ", theirs)));
        }

        if (IsMutual(column))
        {
            var recorded = SplitLinks(_rows[row][column]);
            recorded.RemoveAll(i => !Holds(ids, i));
            recorded.AddRange(ids.Where(i => !Holds(current, i) && !string.Equals(i, own, StringComparison.OrdinalIgnoreCase)));
            string value = string.Join(", ", recorded);
            if (value != _rows[row][column]) writes.Add(new LinkWrite(this, row, column, value));
            return writes;
        }

        foreach (string id in ids.Where(i => !Holds(current, i)))
        {
            if (Links.Find(id) is not { Table: { } found } target || found != table) continue;
            if (table.IsFormula(target.Row, via)) continue;
            var theirs = table.IsMultiLink(via) ? SplitLinks(table.RecordedLinks(target.Row, via)) : new List<string>();
            theirs.Add(own);
            writes.Add(new LinkWrite(table, target.Row, via, string.Join(", ", theirs)));
        }
        return writes;
    }
}
