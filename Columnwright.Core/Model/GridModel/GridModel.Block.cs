using System.Globalization;

namespace Columnwright;

/// <summary>What a block of cells adds up to, for the status bar.</summary>
/// <param name="Count">Cells that hold something.</param>
/// <param name="Numbers">How many of them are numbers, which is what <paramref name="Sum"/> adds.</param>
/// <param name="Errors">Formulas that show an error, and so are not in the sum.</param>
/// <param name="Waiting">Formulas whose query has not been run yet, which are not errors.</param>
/// <param name="Currency">The format of the columns the numbers are in, if it is the same currency for all of them.</param>
internal sealed record BlockSummary(int Count, int Numbers, double Sum, int Errors, int Waiting, ColumnFormat? Currency)
{
    public string Describe(CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (Count == 0) return string.Empty;

        var parts = new List<string>();
        if (Numbers > 0)
        {
            parts.Add("Sum: " + Show(Sum, culture, "#,0.##########"));
            parts.Add("Average: " + Show(Sum / Numbers, culture, "#,0.####"));
        }
        parts.Add("Count: " + Count.ToString("N0", culture));
        if (Errors > 0) parts.Add(Errors == 1 ? "1 error" : $"{Errors.ToString("N0", culture)} errors");
        if (Waiting > 0) parts.Add($"{Waiting.ToString("N0", culture)} not run yet (F9)");
        return string.Join("   ", parts);
    }

    private string Show(double number, CultureInfo culture, string format)
    {
        double size = Math.Abs(number);
        // Too large to write out, or so small that the format would make it 0.
        if (size >= 1e15 || (size > 0 && size < 0.001 && Currency == null)) return number.ToString("G6", culture);
        // As a decimal it has the 15 digits a spreadsheet shows, so that 0.1 + 0.2 is 0.3.
        return Currency?.ShowNumber(number, string.Empty, culture) ?? ((decimal)number).ToString(format, culture);
    }
}

/// <summary>A row taken out of a table, and what it takes to put it back.</summary>
/// <param name="Row">Its number before any of the rows were taken out.</param>
/// <param name="Position">Where it showed.</param>
internal readonly record struct DeletedRow(int Row, string[] Cells, int Height, int Position);

// What is done to a block of cells or several rows at once. The rows are given one by one, because a sorted or filtered
// view shows rows next to each other that are apart in the table.
public sealed partial class GridModel
{
    /// <summary>What copying a cell gives other programs: its value, except that a link gives the name rather than the ID.</summary>
    internal string CopiedText(int row, int column) =>
        IsLink(column) || IsBacklinks(column) ? GetDisplay(row, column) : GetCell(row, column);

    /// <summary>
    /// What copying a cell gives another cell: its source, so that a formula is still a formula (it refers to columns of
    /// its own row). A list of links has none, and gives what it lists.
    /// </summary>
    internal string CopiedSource(int row, int column) =>
        IsBacklinks(column) || IsMutual(column) ? GetCell(row, column) : GetEffectiveSource(row, column);

    /// <summary>
    /// Clears a block, as one change. IDs stay, because other rows may link to them, and so do lists of the rows that
    /// link here, which are kept in those rows.
    /// </summary>
    internal List<CellChange> ClearCells(IReadOnlyList<int> rows, int left, int right)
    {
        var changes = new List<CellChange>();
        for (int c = left; c <= right; c++)
        {
            if (c == IdColumn || IsBacklinks(c)) continue;
            foreach (int r in rows)
            {
                if (!IsMutual(c)) Write(this, r, c, string.Empty, changes);
                else // recorded on one row or the other
                    foreach (var write in PlanLinks(r, c, Array.Empty<string>()))
                        Write(write.Table, write.Row, write.Column, write.Value, changes);
            }
        }
        Announce(changes);
        return changes;
    }

    /// <summary>
    /// Copies the cells of the source rows into the rows of <paramref name="through"/>, starting over when the sources run
    /// out. Columns that can't be filled are passed over.
    /// </summary>
    internal List<CellChange> FillCells(IReadOnlyList<int> source, IReadOnlyList<int> through, int left, int right, bool blanksOnly)
    {
        var changes = new List<CellChange>();
        for (int c = left; c <= right; c++)
            for (int i = 0; i < source.Count; i++)
            {
                string value = _rows[source[i]][c];
                foreach (int r in FillTargets(c, source[i], EveryNth(through, i, source.Count), blanksOnly))
                    Write(this, r, c, NormalizeCell(r, c, value), changes);
            }
        Announce(changes);
        return changes;
    }

    /// <summary>Replaces text in cells, given as places (see <see cref="Finder"/>), as one change.</summary>
    internal List<CellChange> ReplaceIn(IEnumerable<long> places, string what, string with)
    {
        var changes = new List<CellChange>();
        // All of them are worked out first: whether a cell can be changed may depend on the others.
        var cells = places.Select(p => Finder.CellAt(this, p)).Select(c => (c.Row, c.Column, Text: Finder.Replaced(this, c.Row, c.Column, what, with))).ToList();
        foreach (var (row, column, text) in cells)
        {
            if (text == null) continue;
            string stored = _columns[column].Format is { } format ? format.ToStored(text, CultureInfo.CurrentCulture) : text;
            Write(this, row, column, NormalizeCell(row, column, stored), changes);
        }
        Announce(changes);
        return changes;
    }

    private static IEnumerable<int> EveryNth(IReadOnlyList<int> rows, int from, int step)
    {
        for (int i = from; i < rows.Count; i += step) yield return rows[i];
    }

    /// <summary>Adds up a block. IDs and row numbers are counted but not added, and neither are dates.</summary>
    internal BlockSummary Summarize(IReadOnlyList<int> rows, int left, int right)
    {
        int count = 0, numbers = 0, errors = 0, waiting = 0;
        double sum = 0;
        ColumnFormat? currency = null;
        bool mixed = false;
        for (int c = left; c <= right; c++)
        {
            bool adds = c != IdColumn && c != RowNumberColumn && _columns[c].Format?.IsDate != true;
            int before = numbers;
            foreach (int r in rows)
            {
                if (GetCellError(r, c) != null)
                {
                    count++;
                    if (IsWaiting(r, c)) waiting++;
                    else errors++;
                    continue;
                }
                string text = GetCell(r, c);
                if (string.IsNullOrWhiteSpace(text)) continue;
                count++;
                if (!adds || !ShowsNumber(r, c)) continue;
                double? number = IsFormula(r, c) ? ResultsFor(r).Cells[c].Number : null;
                if (number == null && FormulaValue.ParseLiteral(text).TryGetNumber(out double typed)) number = typed;
                sum += number ?? 0;
                numbers++;
            }
            if (numbers == before) continue;
            var format = _columns[c].Format is { IsCurrency: true } money ? money : null;
            mixed |= before > 0 && format != currency;
            currency = format;
        }
        return new BlockSummary(count, numbers, sum, errors, waiting, mixed ? null : currency);
    }

    // ── several rows ────────────────────────────────────────────────────

    /// <summary>Takes out rows, given in the order they show, and returns what puts them back.</summary>
    internal DeletedRow[] RemoveRows(IReadOnlyCollection<int> rows)
    {
        var removed = rows.Select(r => new DeletedRow(r, _rows[r].ToArray(), _rowHeights[r], View.ViewRow(r))).ToArray();
        var gone = new bool[_rows.Count];
        foreach (int r in rows)
        {
            Uncount(r);
            gone[r] = true;
        }

        void Drop<T>(List<T> list)
        {
            int kept = 0;
            for (int r = 0; r < gone.Length; r++)
                if (!gone[r]) list[kept++] = list[r];
            list.RemoveRange(kept, list.Count - kept);
        }
        Drop(_rows);
        Drop(_rowHeights);
        Drop(_rowLines);
        Drop(_formulaCounts);
        Drop(_results);
        _view?.RowsRemoved(gone);
        Touch(); // every total, rank and neighbour may have changed
        if (removed.Length > 0) RaiseStructureChanged(false, _formulaCounts.Any(n => n > 0) ? 0 : rows.Min());
        return removed;
    }

    /// <summary>Puts back the rows that <see cref="RemoveRows"/> took out, where they were and as they showed.</summary>
    internal void RestoreRows(IReadOnlyList<DeletedRow> rows)
    {
        if (rows.Count == 0) return;
        var back = rows.OrderBy(r => r.Row).ToArray();

        void Weave<T>(List<T> list, Func<DeletedRow, T> item)
        {
            var kept = list.ToArray();
            list.Clear();
            int next = 0;
            foreach (T old in kept)
            {
                while (next < back.Length && back[next].Row == list.Count) list.Add(item(back[next++]));
                list.Add(old);
            }
            while (next < back.Length) list.Add(item(back[next++]));
        }
        // Columnwright may have put its ID column after the others since.
        Weave(_rows, r => r.Cells.Concat(Enumerable.Repeat(string.Empty, _columns.Count)).Take(_columns.Count).ToList());
        Weave(_rowHeights, r => r.Height);
        Weave(_rowLines, _ => 1);
        Weave(_formulaCounts, _ => 0);
        Weave(_results, _ => null);
        foreach (var row in back) Count(row.Row);
        _view?.RowsRestored(back);
        Touch();
        RaiseStructureChanged(false, _formulaCounts.Any(n => n > 0) ? 0 : back[0].Row);
    }

    /// <summary>How many link cells, in any table, lead to one of these rows from a row that isn't among them.</summary>
    internal int CountLinksTo(IReadOnlyCollection<int> rows)
    {
        int id = IdColumn;
        if (id < 0) return 0;
        var ids = rows.Select(r => GetCell(r, id)).Where(v => v.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (ids.Count == 0) return 0;

        var own = rows.ToHashSet();
        int count = 0;
        foreach (var table in Links.Tables)
            for (int c = 0; c < table.ColumnCount; c++)
            {
                if (table.LinkTarget(c) != this) continue;
                for (int r = 0; r < table.RowCount; r++)
                    if ((table != this || !own.Contains(r)) && SplitLinks(table.RecordedLinks(r, c)).Any(ids.Contains))
                        count++;
            }
        return count;
    }
}
