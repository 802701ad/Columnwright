using System.Globalization;

namespace Exceler;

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

    /// <summary>Sorts by a column. Columns sorted by before decide between rows that are equal in this one.</summary>
    public void Sort(int column, bool descending)
    {
        _sorts.RemoveAll(s => s.Column == column);
        _sorts.Insert(0, (column, descending));
        if (_sorts.Count > MaxSortKeys) _sorts.RemoveAt(MaxSortKeys);
        Apply();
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

    /// <summary>
    /// The values a filter on the column can choose from: what it shows in the rows that the other columns' filters
    /// keep, in sorting order, each once.
    /// </summary>
    public List<string> FilterChoices(int column) =>
        Enumerable.Range(0, _model.RowCount)
            .Where(row => Passes(row, column))
            .Select(row => (Key: KeyOf(row, column), Text: _model.GetDisplay(row, column)))
            .DistinctBy(v => v.Text, StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v.Key, Comparer<SortKey>.Create((a, b) => Compare(a, b, false)))
            .Select(v => v.Text)
            .ToList();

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
            var keys = _sorts.Select(s => rows.ToDictionary(row => row, row => KeyOf(row, s.Column))).ToArray();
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
        _positions = null;
    }

    /// <summary>Moves a shown row to a position, so that a new row appears where it was asked for.</summary>
    internal void Place(int row, int position)
    {
        if (_order == null || !_order.Remove(row)) return;
        _order.Insert(Math.Clamp(position, 0, _order.Count), row);
        _positions = null;
    }

    // ── kept in step by the model ───────────────────────────────────────

    internal void RowInserted(int row)
    {
        if (_order == null) return;
        for (int i = 0; i < _order.Count; i++)
            if (_order[i] >= row) _order[i]++;
        _order.Add(row);
        _positions = null;
    }

    internal void RowRemoved(int row)
    {
        if (_order == null) return;
        _order.Remove(row);
        for (int i = 0; i < _order.Count; i++)
            if (_order[i] > row) _order[i]--;
        _positions = null;
        if (_order.Count == 0) Clear();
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

    private void SetOrder(List<int>? order)
    {
        _order = order;
        _positions = null;
    }

    private bool Passes(int row, int exceptColumn) =>
        _filters.All(f => f.Key == exceptColumn || f.Value.Contains(_model.GetDisplay(row, f.Key)));

    // Numbers come before text, and blanks come last whichever way the column is sorted.
    private readonly record struct SortKey(int Kind, double Number, string Text);

    private SortKey KeyOf(int row, int column)
    {
        // The unformatted value orders numbers and ISO dates properly; a link's value is an ID, so it goes by name.
        string text = _model.IsLink(column) || _model.IsBacklinks(column)
            ? _model.GetDisplay(row, column)
            : _model.GetCell(row, column);
        if (string.IsNullOrWhiteSpace(text)) return new SortKey(2, 0, string.Empty);
        return TryNumber(text, out double number) ? new SortKey(0, number, string.Empty) : new SortKey(1, 0, text);
    }

    private static bool TryNumber(string text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private static int Compare(SortKey a, SortKey b, bool descending)
    {
        if (a.Kind == 2 || b.Kind == 2) return a.Kind.CompareTo(b.Kind);
        int cmp = a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind)
            : a.Kind == 0 ? a.Number.CompareTo(b.Number)
            : NaturalText.Compare(a.Text, b.Text, CultureInfo.CurrentCulture);
        return descending ? -cmp : cmp;
    }
}
