using System.Globalization;

namespace Columnwright;

/// <summary>One cell changed by a paste, with its source before and after.</summary>
internal readonly record struct CellChange(GridModel Table, int Row, int Column, string Old, string New);

/// <summary>What pasting a block did.</summary>
internal sealed record PasteResult(IReadOnlyList<CellChange> Changes, int RowsAdded, int Skipped);

// Pasting a block of cells, as copied from a spreadsheet.
public sealed partial class GridModel
{
    /// <summary>
    /// Writes a block with its first cell at (top, left), adding rows as needed. Each cell is read as if typed: local dates
    /// become ISO and names in link columns become IDs. The ID column and "rows that link here" columns are left alone, as
    /// is anything beyond the last column. Listeners are told once, not cell by cell.
    /// </summary>
    internal PasteResult PasteBlock(int top, int left, IReadOnlyList<string[]> block, CultureInfo? culture = null,
        IReadOnlyList<int>? targets = null) // the row for each line of the block, when they are not top, top + 1, ...
    {
        culture ??= CultureInfo.CurrentCulture;
        var changes = new List<CellChange>();
        int added = 0, skipped = 0;
        var resolvers = new Dictionary<int, Func<string, string>>();
        var wasBlank = new List<int>();

        BeginUpdate();
        int last = targets?.Max() ?? top + block.Count - 1;
        while (_rows.Count <= last)
        {
            AddRow();
            added++;
        }

        for (int i = 0; i < block.Count; i++)
        {
            int row = targets?[i] ?? top + i;
            if (IsBlankRow(row)) wasBlank.Add(row);
            for (int j = 0; j < block[i].Length && left + j < _columns.Count; j++)
            {
                int column = left + j;
                string text = TextLines.NormalizeNewlines(block[i][j]);
                if (column == IdColumn || IsBacklinks(column))
                {
                    if (text.Length > 0) skipped++;
                    continue;
                }
                if (IsMutual(column))
                {
                    // Recorded on one row or the other, so planned like an edit of the list.
                    foreach (var write in PlanLinks(row, column, ParseLinks(column, text)))
                        Write(write.Table, write.Row, write.Column, write.Value, changes);
                    continue;
                }
                if (_columns[column].Format is { } format)
                    text = format.ToStored(text, culture);
                if (IsLink(column) && text.Length > 0 && !FormulaSyntax.IsFormula(text))
                {
                    if (!resolvers.TryGetValue(column, out var resolve))
                        resolvers[column] = resolve = LinkResolver(column);
                    text = resolve(text);
                }
                Write(this, row, column, NormalizeCell(row, column, text), changes);
            }
        }

        foreach (int row in wasBlank.Where(r => !IsBlankRow(r)))
            foreach (var (column, value) in ApplyDefaults(row, number: false))
                changes.Add(new CellChange(this, row, column, string.Empty, value));
        changes.AddRange(NumberNewRows());

        EndUpdate();
        Announce(changes);
        return new PasteResult(changes, added, skipped);
    }

    /// <summary>Puts back, or again applies, the changes of a paste.</summary>
    internal static void Replay(IReadOnlyList<CellChange> changes, bool undo)
    {
        foreach (var change in undo ? changes.Reverse() : changes)
            change.Table.Store(change.Row, change.Column, undo ? change.Old : change.New);
        Announce(changes);
    }

    private static void Write(GridModel table, int row, int column, string value, List<CellChange> changes)
    {
        string old = table._rows[row][column];
        if (old == value) return;
        table.Store(row, column, value);
        changes.Add(new CellChange(table, row, column, old, value));
    }

    /// <summary>Changes a cell without telling anyone; <see cref="Announce"/> does that once for all of them.</summary>
    private void Store(int row, int column, string value)
    {
        Uncount(row);
        _rows[row][column] = value;
        Count(row);
    }

    private static void Announce(IReadOnlyList<CellChange> changes)
    {
        foreach (var group in changes.GroupBy(c => c.Table))
        {
            var table = group.Key;
            int first = group.Min(c => c.Row);
            table.Touch();
            table.RaiseStructureChanged(false, first);
            table.CellChanged?.Invoke(table, new CellChangedEventArgs(first, group.First().Column));
        }
    }

    /// <summary>
    /// Like <see cref="ResolveLinkInput"/>, but lists the linked table's names once, so that a long column is quick.
    /// </summary>
    private Func<string, string> LinkResolver(int column)
    {
        if (LinkTarget(column) is not { } table) return text => text;

        var choices = LinkChoices(column);
        var ids = new HashSet<string>(choices.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
        var names = choices.GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        string Resolve(string part) => ids.Contains(part) ? part : names.GetValueOrDefault(part.Trim(), part);

        if (!IsMultiLink(column)) return Resolve;
        return text => Resolve(text) is var whole && whole != text
            ? whole // a name may itself hold a comma
            : string.Join(", ", SplitLinks(text).Select(Resolve).Distinct(StringComparer.OrdinalIgnoreCase));
    }
}
