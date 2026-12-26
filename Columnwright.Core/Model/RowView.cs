using System.Globalization;

namespace Columnwright;

/// <summary>
/// Which rows of a table the grid shows, and in what order. Sorting and filtering change only this: the table keeps
/// its rows where they are, so formulas, SQL and saving are not affected.
/// </summary>
/// <remarks>
/// The order is worked out when a sort or filter is chosen (or reapplied), not on every edit, so that a row does not
/// jump away, or vanish, while it is being typed into. Rows added later are shown. A view never ends up empty while
/// the table has rows.
/// </remarks>
public sealed class RowView
{
    private const int MaxSortKeys = 3;

    private readonly GridModel _model;
    private readonly Dictionary<int, HashSet<string>> _filters = new(); // column -> the displayed values kept
    private readonly List<(int Column, bool Descending)> _sorts = new(); // the latest first
    private List<int>? _order;   // model rows in the order shown; null = all of them, as they are
    private int[]? _positions;   // model row -> position shown, or -1

    internal RowView(GridModel model) => _model = model;

    public bool IsActive => _order != null;
    public bool IsFiltered => _filters.Count > 0;
    public bool IsSorted => _sorts.Count > 0;

    /// <summary>How many rows are shown.</summary>
    public int Count => _order?.Count ?? _model.RowCount;

    /// <summary>The table row shown at a position.</summary>
    public int ModelRow(int position) => _order?[position] ?? position;

    /// <summary>Where a table row is shown, or -1 if it is filtered out.</summary>
    public int ViewRow(int row)
    {
        if (row < 0 || row >= _model.RowCount) return -1;
        if (_order == null) return row;
        if (_positions == null)
        {
            _positions = new int[_model.RowCount];
            Array.Fill(_positions, -1);
            for (int i = 0; i < _order.Count; i++) _positions[_order[i]] = i;
        }
        return _positions[row];
    }

    public bool IsColumnFiltered(int column) => _filters.ContainsKey(column);

    /// <summary>False ascending, true descending, null when the column is not the one sorted by first.</summary>
    public bool? SortDirection(int column) =>
        _sorts.Count > 0 && _sorts[0].Column == column ? _sorts[0].Descending : null;

    /// <summary>The columns sorted by, the one that decides first in front.</summary>
    internal IReadOnlyList<(int Column, bool Descending)> Sorts => _sorts;

    /// <summary>Sorts by a column. Columns sorted by before decide between rows that are equal in this one.</summary>
    public void Sort(int column, bool descending)
    {
        _sorts.RemoveAll(s => s.Column == column);
        _sorts.Insert(0, (column, descending));
        if (_sorts.Count > MaxSortKeys) _sorts.RemoveAt(MaxSortKeys);
        Apply();
    }

    /// <summary>
    /// What a click on a column's header does: sorts by it, then the other way round, then not at all. With
    /// <paramref name="add"/> it does so for this column alone, after the ones already sorted by; otherwise it replaces them.
    /// </summary>
    /// <remarks>
    /// The column that the table goes by has no use for a sort in the same direction, which would look like nothing
    /// happened, so it only goes back and forth between the table's order and its opposite.
    /// </remarks>
    /// <returns>False if there is nothing in the column to sort by.</returns>
    internal bool ClickSort(int column, bool add)
    {
        int at = _sorts.FindIndex(s => s.Column == column);
        if (at < 0 && Enumerable.Range(0, _model.RowCount).All(row => _model.GetDisplay(row, column).Length == 0)) return false;

        if (add && _sorts.Count > 0)
        {
            if (at < 0)
            {
                if (_sorts.Count == MaxSortKeys) _sorts.RemoveAt(MaxSortKeys - 1);
                _sorts.Add((column, false));
            }
            else if (!_sorts[at].Descending) _sorts[at] = (column, true);
            else _sorts.RemoveAt(at);
            Apply();
            return true;
        }

        bool? now = SortDirection(column);
        bool? next = now switch { null => false, false => true, true => null };
        if (_model.RowOrder is { By.Count: > 0 } order && _model.ResolveColumn(order.By[0]) == column)
        {
            bool shown = order.LastFirst && !order.IsSeparate(order.By[0]);
            next = _sorts.Count == 0 || now == shown ? !shown : null;
        }
        _sorts.Clear();
        if (next is { } descending) _sorts.Add((column, descending));
        Apply();
        return true;
    }

    public void ClearSort()
    {
        _sorts.Clear();
        Apply();
    }

    /// <summary>Keeps the rows whose column shows one of these values; null removes the column's filter.</summary>
    public void Filter(int column, IEnumerable<string>? values)
    {
        if (values == null) _filters.Remove(column);
        else _filters[column] = new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
        Apply();
    }

    public void Clear()
    {
        _filters.Clear();
        _sorts.Clear();
        SetOrder(null);
    }

    /// <summary>Shows the same rows in the same places as the view of a table with the same rows and columns.</summary>
    internal void CopyFrom(RowView other)
    {
        _filters.Clear();
        foreach (var (column, values) in other._filters) _filters[column] = new HashSet<string>(values, values.Comparer);
        _sorts.Clear();
        _sorts.AddRange(other._sorts);
        SetOrder(other._order?.ToList());
    }

    /// <summary>
    /// The values a filter on the column can choose from: what it shows in the rows that the other columns' filters
    /// keep, in sorting order, each once.
    /// </summary>
    public List<string> FilterChoices(int column)
    {
        var rows = Enumerable.Range(0, _model.RowCount)
            .Where(row => Passes(row, column))
            .DistinctBy(row => _model.GetDisplay(row, column), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return rows.Zip(KeysOf(rows, column))
            .OrderBy(v => v.Second, Comparer<SortKey>.Create((x, y) => Compare(x, y, false)))
            .Select(v => _model.GetDisplay(v.First, column))
            .ToList();
    }

    /// <summary>True when the column's filter keeps this value (or there is no filter on it).</summary>
    public bool Keeps(int column, string value) => !_filters.TryGetValue(column, out var kept) || kept.Contains(value);

    /// <summary>
    /// What typing in the filter's search box finds: values containing the text, or, when it starts with
    /// &gt; &lt; &gt;= &lt;= = or &lt;&gt;, values that compare that way (as numbers when both are numbers).
    /// </summary>
    public static bool Matches(string value, string search)
    {
        search = search.Trim();
        if (search.Length == 0) return true;

        string? op = new[] { ">=", "<=", "<>", ">", "<", "=" }.FirstOrDefault(o => search.StartsWith(o, StringComparison.Ordinal));
        if (op == null) return value.Contains(search, StringComparison.CurrentCultureIgnoreCase);

        string operand = search[op.Length..].Trim();
        int cmp;
        if (TryNumber(operand, out double wanted))
        {
            // A blank or a word is neither more nor less than a number.
            if (!TryNumber(value, out double actual)) return op == "<>";
            cmp = actual.CompareTo(wanted);
        }
        else
        {
            if (operand.Length == 0 && op is not ("=" or "<>")) return true; // the operand is still to be typed
            if (value.Length == 0 && operand.Length > 0) return op == "<>";
            cmp = NaturalText.Compare(value, operand, CultureInfo.CurrentCulture); // as the column sorts
        }
        return op switch
        {
            ">" => cmp > 0,
            "<" => cmp < 0,
            ">=" => cmp >= 0,
            "<=" => cmp <= 0,
            "<>" => cmp != 0,
            _ => cmp == 0,
        };
    }

    /// <summary>Filters and sorts again, for values that have changed since.</summary>
    public void Apply()
    {
        if (_filters.Count == 0 && _sorts.Count == 0)
        {
            SetOrder(null);
            return;
        }

        var rows = Enumerable.Range(0, _model.RowCount).Where(row => Passes(row, -1)).ToList();
        if (rows.Count == 0 && _model.RowCount > 0) // nothing left to show: the filters are dropped
        {
            _filters.Clear();
            Apply();
            return;
        }

        if (_sorts.Count > 0)
        {
            var shown = rows.ToArray();
            var keys = _sorts.Select(s => shown.Zip(KeysOf(shown, s.Column)).ToDictionary(p => p.First, p => p.Second)).ToArray();
            rows.Sort((a, b) =>
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    int cmp = Compare(keys[i][a], keys[i][b], _sorts[i].Descending);
                    if (cmp != 0) return cmp;
                }
                return a.CompareTo(b); // equal rows stay in the table's order
            });
        }
        SetOrder(rows);
    }

    /// <summary>Shows a row the filter has hidden, because something needs to go to it.</summary>
    internal void Reveal(int row)
    {
        if (_order == null || row < 0 || row >= _model.RowCount || ViewRow(row) >= 0) return;
        int at = _order.FindIndex(r => r > row);
        _order.Insert(at < 0 ? _order.Count : at, row);
        Moved();
    }

    /// <summary>Moves a shown row to a position, so that a new row appears where it was asked for.</summary>
    internal void Place(int row, int position)
    {
        if (_order == null || !_order.Remove(row)) return;
        _order.Insert(Math.Clamp(position, 0, _order.Count), row);
        Moved();
    }

    // ── kept in step by the model ───────────────────────────────────────

    internal void RowInserted(int row)
    {
        if (_order == null) return;
        for (int i = 0; i < _order.Count; i++)
            if (_order[i] >= row) _order[i]++;
        _order.Add(row);
        Moved();
    }

    internal void RowRemoved(int row)
    {
        if (_order == null) return;
        _order.Remove(row);
        for (int i = 0; i < _order.Count; i++)
            if (_order[i] > row) _order[i]--;
        Moved();
        if (_order.Count == 0) Clear();
    }

    /// <summary>Several rows were taken out at once: those marked.</summary>
    internal void RowsRemoved(bool[] gone)
    {
        if (_order == null) return;
        var now = new int[gone.Length];
        for (int r = 0, kept = 0; r < gone.Length; r++) now[r] = gone[r] ? -1 : kept++;
        _order = _order.Select(r => now[r]).Where(r => r >= 0).ToList();
        Moved();
        if (_order.Count == 0) Clear();
    }

    /// <summary>Those rows were put back. They show where they did.</summary>
    internal void RowsRestored(IReadOnlyList<DeletedRow> rows)
    {
        if (_order == null) return;
        var back = rows.Select(r => r.Row).ToHashSet();
        var now = Enumerable.Range(0, _model.RowCount).Where(r => !back.Contains(r)).ToArray();
        for (int i = 0; i < _order.Count; i++) _order[i] = now[_order[i]];
        foreach (var row in rows.OrderBy(r => r.Position))
            _order.Insert(Math.Clamp(row.Position, 0, _order.Count), row.Row);
        Moved();
    }

    /// <summary>The table's rows were rearranged: at each place is now the row that had the number given.</summary>
    internal void RowsMoved(int[] rows)
    {
        if (_order == null) return;
        var places = GridModel.Inverse(rows);
        for (int i = 0; i < _order.Count; i++) _order[i] = places[_order[i]];
        Moved();
        if (_sorts.Count == 0) _order.Sort(); // only filtered, so shown in the table's order
    }

    internal void ColumnInserted(int column) => ShiftColumns(column, 1);

    internal void ColumnRemoved(int column)
    {
        bool used = _filters.Remove(column) | _sorts.RemoveAll(s => s.Column == column) > 0;
        ShiftColumns(column + 1, -1);
        if (used) Apply();
    }

    private void ShiftColumns(int from, int by)
    {
        var moved = _filters.Where(f => f.Key >= from).ToList();
        foreach (var f in moved) _filters.Remove(f.Key);
        foreach (var f in moved) _filters[f.Key + by] = f.Value;
        for (int i = 0; i < _sorts.Count; i++)
            if (_sorts[i].Column >= from) _sorts[i] = (_sorts[i].Column + by, _sorts[i].Descending);
    }

    /// <summary>Changes whenever other rows show, or the same ones elsewhere.</summary>
    internal int Stamp { get; private set; }

    private void Moved()
    {
        _positions = null;
        Stamp++;
    }

    private void SetOrder(List<int>? order)
    {
        _order = order;
        Moved();
    }

    private bool Passes(int row, int exceptColumn) =>
        _filters.All(f => f.Key == exceptColumn || f.Value.Contains(_model.GetDisplay(row, f.Key)));

    /// <summary>What each of the rows given sorts by. The unformatted value is used; a link's is an ID, so it goes by name.</summary>
    private SortKey[] KeysOf(int[] rows, int column)
    {
        bool byName = _model.IsLink(column) || _model.IsBacklinks(column);
        var keys = rows.Select(row => SortKey.Of(byName ? _model.GetDisplay(row, column) : _model.GetCell(row, column))).ToArray();
        CalendarNames.Apply(keys, first: _model.RowOrder?.First);
        return keys;
    }

    private static bool TryNumber(string text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private static int Compare(SortKey a, SortKey b, bool descending) =>
        SortKey.Compare(a, b, descending, CultureInfo.CurrentCulture);
}
