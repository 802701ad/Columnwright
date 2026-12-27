using System.Globalization;

namespace Columnwright;

/// <summary>Something that leaves the declared order open, and a row it is about. <paramref name="Tie"/>: rows that are the same in it.</summary>
internal sealed record OrderProblem(string Text, int Row, bool Tie = false);

/// <summary>What an order comes to for one row, as a sentence about it and the row before or after.</summary>
internal sealed record OrderExample(int Row, string Text);

// The order declared for the table (see TableOrder): keeping the rows in it, numbering them where the order is the one
// they were entered in, and having the formulas follow it.
public sealed partial class GridModel
{
    private TableOrder? _rowOrder;
    private readonly Dictionary<CallNode, CallNode> _inTableOrder = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<FormulaNode> _linkKeys = new(ReferenceEqualityComparer.Instance); // of those calls: keys that go by a link's name
    private (int Generation, IReadOnlyList<OrderProblem> Problems)? _orderProblems;

    /// <summary>The order declared for the rows, or null if nobody has said.</summary>
    internal TableOrder? RowOrder => _rowOrder;

    /// <summary>The column that Columnwright numbers as rows are entered, or -1.</summary>
    internal int RowNumberColumn => _rowOrder is { Numbered: true } order ? ResolveColumn(order.By[^1]) : -1;

    /// <summary>Why the table can't have this order, or null if it can.</summary>
    internal string? CheckRowOrder(TableOrder order)
    {
        if (order.By.Count == 0) return "Name at least one column.";
        if (order.By.Distinct(StringComparer.OrdinalIgnoreCase).Count() < order.By.Count) return "The same column is named twice.";
        foreach (string name in order.By.Concat(order.Separate))
        {
            int column = ResolveColumn(name);
            if (column < 0) return $"There is no column '{name}'.";
            if (WhyNotOrderBy(column) is { } why) return why;
        }
        if (order.First != null && !CalendarNames.IsMonth(order.First) && !CalendarNames.IsWeekday(order.First))
            return $"'{order.First}' is not the name of a month or a weekday.";
        return null;
    }

    /// <summary>Why a column says nothing about the order of the rows, or null if rows can go by it.</summary>
    internal string? WhyNotOrderBy(int column)
    {
        string name = _columns[column].Header;
        if (column == IdColumn) return "The ID column says nothing about order: IDs are random.";
        if (IsBacklinks(column) || IsMultiLink(column)) return $"'{name}' lists several rows, so rows can't go by it.";
        return FollowsRowOrder(column, new HashSet<int>())
            ? $"'{name}' is calculated from other rows, so it needs an order before it can give one."
            : null;
    }

    /// <summary>True if a formula of the column uses a function that goes by the order of the table, itself or through other columns.</summary>
    private bool FollowsRowOrder(int column, HashSet<int> seen)
    {
        if (!seen.Add(column) || _columnFormulaCounts[column] == 0) return false;
        var sources = new HashSet<string>(StringComparer.Ordinal);
        for (int r = 0; r < _rows.Count; r++)
        {
            string source = GetEffectiveSource(r, column);
            if (!FormulaSyntax.IsFormula(source) || !sources.Add(source)) continue;
            var formula = _engine.GetFormula(source);
            if (OrderFunctionsIn(formula.Calls).Any()) return true;
            foreach (string name in formula.References)
                if (ResolveColumn(name) is var used && used >= 0 && FollowsRowOrder(used, seen)) return true;
        }
        return false;
    }

    /// <summary>Records the order without moving any row; <see cref="DeclareRowOrder"/> does the whole job.</summary>
    /// <exception cref="FormatException">The table can't have this order.</exception>
    internal void SetRowOrder(TableOrder? order)
    {
        if (order != null)
        {
            if (CheckRowOrder(order) is { } problem) throw new FormatException(problem);
            IReadOnlyList<string> Exact(IReadOnlyList<string> names) => names.Select(n => _columns[ResolveColumn(n)].Header).ToList();
            order = order with { By = Exact(order.By), Separate = Exact(order.Separate) };
        }
        if (Equals(order, _rowOrder)) return;
        _rowOrder = order;
        RefreshFormulaRows();
        RaiseStructureChanged(false, 0);
    }

    /// <summary>
    /// Declares the order of the table: adds the column of row numbers if the order needs one and it isn't there, and
    /// puts the rows in order.
    /// </summary>
    internal void DeclareRowOrder(TableOrder order)
    {
        BeginUpdate();
        try
        {
            if (order.Numbered && ResolveColumn(order.By[^1]) < 0)
                InsertColumn(0, order.By[^1]);
            SetRowOrder(order);
            // Going by nothing but the order entered means the order they are in now.
            if (order.Numbered && order.By.Count == 1) NumberRows(Enumerable.Range(0, _rows.Count).Where(HasData).ToList());
            ArrangeRows();
        }
        finally { EndUpdate(); }
    }

    /// <summary>True if declaring the order would add a column of row numbers to the table.</summary>
    internal bool AddsRowNumbers(TableOrder order) => order.Numbered && ResolveColumn(order.By[^1]) < 0;

    /// <summary>A name for a new column of row numbers.</summary>
    internal string NewRowNumberName()
    {
        string name = TableOrder.RowColumn;
        for (int i = 2; ResolveColumn(name) >= 0; i++) name = $"{TableOrder.RowColumn} {i}";
        return name;
    }

    // ── keeping the rows in order ───────────────────────────────────────

    /// <summary>The keys of every row for an order, <c>By.Count</c> to a row. Rows with nothing in them have blank ones.</summary>
    private SortKey[] OrderKeys(TableOrder order)
    {
        int n = order.By.Count;
        var keys = new SortKey[_rows.Count * n];
        for (int k = 0; k < n; k++)
        {
            int column = ResolveColumn(order.By[k]);
            for (int r = 0; r < _rows.Count; r++)
                keys[r * n + k] = !HasData(r) ? SortKey.Blank
                    : column >= 0 ? OrderKey(r, column)
                    : SortKey.OfNumber(order.LastFirst ? -r : r); // row numbers still to be given
            CalendarNames.Apply(keys, k, n, order.First);
        }
        return keys;
    }

    private SortKey OrderKey(int row, int column) =>
        IsLink(column) ? SortKey.Of(GetDisplay(row, column)) // an ID says nothing; the name of the row does
        : GetCellError(row, column) != null ? SortKey.Blank
        : SortKey.Of(GetCell(row, column));

    /// <summary>Compares two rows by their keys. Rows that are equal in all of them keep their places.</summary>
    private static int CompareRows(TableOrder order, SortKey[] keys, int a, int b)
    {
        int n = order.By.Count;
        for (int k = 0; k < n; k++)
        {
            bool descending = order.LastFirst && !order.IsSeparate(order.By[k]); // the groups themselves stay in order
            int cmp = SortKey.Compare(keys[a * n + k], keys[b * n + k], descending, CultureInfo.InvariantCulture);
            if (cmp != 0) return cmp;
        }
        return a.CompareTo(b);
    }

    /// <summary>
    /// The rows as an order has them (which row comes at each place), or null if they are so already. Rows with nothing in
    /// them go last.
    /// </summary>
    internal int[]? Arrangement(TableOrder order)
    {
        var keys = OrderKeys(order);
        var rows = Enumerable.Range(0, _rows.Count).Where(HasData).ToList();
        for (int i = 1; i < rows.Count; i++)
        {
            if (CompareRows(order, keys, rows[i - 1], rows[i]) < 0) continue;
            rows.Sort((a, b) => CompareRows(order, keys, a, b));
            break;
        }
        rows.AddRange(Enumerable.Range(0, _rows.Count).Where(r => !HasData(r)));
        for (int i = 0; i < rows.Count; i++)
            if (rows[i] != i) return rows.ToArray();
        return null;
    }

    /// <summary>True if <see cref="ArrangeRows"/> would change something: rows out of place, or without their number.</summary>
    internal bool NeedsArranging =>
        _rowOrder != null &&
        (Arrangement(_rowOrder) != null ||
         (RowNumberColumn is var number && number >= 0 &&
          Enumerable.Range(0, _rows.Count).Any(r => HasData(r) && string.IsNullOrWhiteSpace(_rows[r][number]))));
    /// <summary>Puts every row in its place by the declared order, numbering those that need it. Returns true if any moved.</summary>
    internal bool ArrangeRows()
    {
        if (_rowOrder == null) return false;
        BeginUpdate();
        try
        {
            NumberNewRows();
            if (Arrangement(_rowOrder) is not { } rows) return false;
            Reorder(rows);
            return true;
        }
        finally { EndUpdate(); }
    }

    /// <summary>
    /// Where a row belongs, counted without the row itself. That is where it is when it fits between its neighbours, when
    /// a column of the order is still blank, or when no order is declared.
    /// </summary>
    internal int PlaceOf(int row)
    {
        if (_rowOrder is not { } order || !HasData(row)) return row;
        var keys = OrderKeys(order);
        int n = order.By.Count;
        for (int k = 0; k < n; k++)
            if (keys[row * n + k].IsBlank) return row;

        int lastBefore = -1, firstAfter = -1;
        for (int r = 0; r < _rows.Count; r++)
        {
            if (r == row || !HasData(r)) continue;
            if (CompareRows(order, keys, r, row) < 0) lastBefore = r;
            else if (firstAfter < 0) firstAfter = r;
        }
        if (firstAfter > row && lastBefore < row) return row; // among its neighbours, if with unused rows between
        int place = firstAfter >= 0 ? firstAfter : lastBefore + 1;
        return place > row ? place - 1 : place;
    }

    /// <summary>Moves one row. <paramref name="to"/> is counted without it, so that moving it back is the same with the two swapped.</summary>
    internal void MoveRow(int from, int to)
    {
        if (from == to) return;
        var rows = Enumerable.Range(0, _rows.Count).ToList();
        rows.RemoveAt(from);
        rows.Insert(to, from);
        Reorder(rows.ToArray());
    }

    /// <summary>Rearranges the rows: at each place comes the row whose present number is given.</summary>
    internal void Reorder(int[] rows)
    {
        if (rows.Length != _rows.Count) throw new ArgumentException("Every row must have a place.", nameof(rows));

        void Permute<T>(List<T> list)
        {
            var old = list.ToArray();
            for (int i = 0; i < rows.Length; i++) list[i] = old[rows[i]];
        }
        Permute(_rows);
        Permute(_rowHeights);
        Permute(_rowLines);
        Permute(_formulaCounts);
        Permute(_results);
        _view?.RowsMoved(rows);
        Touch();
        RaiseStructureChanged(false, _formulaCounts.Any(n => n > 0) ? 0 : Array.FindIndex(rows.Select((r, i) => r - i).ToArray(), d => d != 0));
    }

    /// <summary>The arrangement that undoes another.</summary>
    internal static int[] Inverse(int[] rows)
    {
        var inverse = new int[rows.Length];
        for (int i = 0; i < rows.Length; i++) inverse[rows[i]] = i;
        return inverse;
    }

    /// <summary>
    /// How many rows would have to move for the table to be in an order: the fewest that, moved, leave the others where
    /// they are.
    /// </summary>
    internal int RowsOutOfPlace(TableOrder order)
    {
        if (Arrangement(order) is not { } rows) return 0;
        var tails = new List<int>(); // longest rising run of row numbers
        int count = 0;
        foreach (int r in rows)
        {
            if (!HasData(r)) continue;
            count++;
            int at = tails.BinarySearch(r);
            if (~at == tails.Count) tails.Add(r); else tails[~at] = r;
        }
        return count - tails.Count;
    }

    // ── row numbers ─────────────────────────────────────────────────────

    /// <summary>Numbers the rows that have no number yet, if the order goes by one. Returns what changed.</summary>
    internal List<CellChange> NumberNewRows()
    {
        int column = RowNumberColumn;
        if (column < 0) return new List<CellChange>();
        var before = Enumerable.Range(0, _rows.Count).Where(r => HasData(r) && string.IsNullOrWhiteSpace(_rows[r][column]))
            .Select(r => (Row: r, Old: _rows[r][column])).ToList();
        if (before.Count > 0) NumberRows(null);
        return before.Select(b => new CellChange(this, b.Row, column, b.Old, _rows[b.Row][column])).ToList();
    }

    /// <summary>Numbers the rows given 1, 2, 3...; with null, only those of the table that have no number yet.</summary>
    private void NumberRows(List<int>? all)
    {
        int column = RowNumberColumn;
        if (column < 0) return;

        var blank = all ?? Enumerable.Range(0, _rows.Count).Where(r => HasData(r) && string.IsNullOrWhiteSpace(_rows[r][column])).ToList();
        if (blank.Count == 0) return;
        if (all == null && Enumerable.Range(0, _rows.Count).Any(r => RowNumber(r, column) != null))
        {
            double last = LastRowNumber(column);
            int end = Enumerable.Range(0, _rows.Count).Last(r => RowNumber(r, column) != null);
            foreach (int r in blank.Where(r => r < end))
            {
                string number = RowNumberFor(r, column, last);
                last = Math.Max(last, RowNumberOf(number) ?? last);
                SetColumnCells(column, new[] { (r, number) });
            }
            SetColumnCells(column, blank.Where(r => r > end)
                .Select((r, i) => (r, (last + 1 + i).ToString("R", CultureInfo.InvariantCulture))).ToList());
            return;
        }

        if (_rowOrder!.LastFirst) blank.Reverse();
        SetColumnCells(column, blank.Select((r, i) => (r, (i + 1).ToString(CultureInfo.InvariantCulture))).ToList());
    }

    private double? RowNumber(int row, int column) => RowNumberOf(_rows[row][column]);

    private static double? RowNumberOf(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number) ? number : null;

    private double LastRowNumber(int column) =>
        Math.Floor(Enumerable.Range(0, _rows.Count).Select(r => RowNumber(r, column) ?? 0).DefaultIfEmpty(0).Max());

    /// <summary>
    /// The number for a new row: the next one, or for a row put between two others a number between theirs. Those are not
    /// changed, so 3.5 comes between 3 and 4.
    /// </summary>
    private string RowNumberFor(int row, int column, double last)
    {
        double number = last + 1;
        if (_rowOrder!.By.Count == 1)
        {
            double? above = null, below = null;
            for (int r = row - 1; r >= 0 && above == null; r--) above = RowNumber(r, column);
            for (int r = row + 1; r < _rows.Count && below == null; r++) below = RowNumber(r, column);
            if (above is { } a && below is { } b) number = a == b ? number : (a + b) / 2;
            else if (below is { } first && !_rowOrder.LastFirst) number = first > 0 ? first / 2 : first - 1; // above the first row
        }
        return number.ToString("R", CultureInfo.InvariantCulture);
    }

    // ── formulas ────────────────────────────────────────────────────────

    /// <summary>
    /// The call as the declared order has it: a function that goes by the order of the rows gets the ORDER BY it doesn't
    /// mention, and starts over where the order does unless its own BY says where. Always the same node for the same call.
    /// </summary>
    private CallNode InTableOrder(CallNode call, AnalyticFunction function)
    {
        if (_rowOrder is not { } order || !function.FollowsOrder || call.Order != null) return call;
        if (_inTableOrder.TryGetValue(call, out var known)) return known;

        var keys = order.By.Select(name =>
        {
            var node = new ReferenceNode(name);
            if (ResolveColumn(name) is var c && c >= 0 && IsLink(c)) _linkKeys.Add(node);
            return new OrderKey(node, false, order.First);
        }).ToList();

        var by = call.By;
        if (by == null)
            foreach (string name in order.Separate)
                by = by == null
                    ? new ReferenceNode(name)
                    : new BinaryNode(BinaryOp.Concat, new BinaryNode(BinaryOp.Concat, by, new TextNode("\u001F")), new ReferenceNode(name));

        return _inTableOrder[call] = call with { Order = keys, By = by };
    }

    /// <summary>The name of the row a link leads to, for going by it.</summary>
    private FormulaValue LinkKey(FormulaNode node, int row)
    {
        if (!_usedLookups) // another table decides, so results are dropped when that changes
        {
            _usedLookups = true;
            _seenVersion = Links.Version;
        }
        return FormulaValue.ParseLiteral(GetDisplay(row, ResolveColumn(((ReferenceNode)node).Name)));
    }

    // ── what is wrong with it ───────────────────────────────────────────

    /// <summary>What leaves the declared order open: rows that are the same in all its columns, or blank in one.</summary>
    internal IReadOnlyList<OrderProblem> OrderProblems()
    {
        if (_rowOrder is not { } order) return Array.Empty<OrderProblem>();
        if (_orderProblems is not { } known || known.Generation != _generation)
            _orderProblems = known = (_generation, OrderProblems(order));
        return known.Problems;
    }

    /// <summary>What would leave an order open if it were declared.</summary>
    internal IReadOnlyList<OrderProblem> OrderProblems(TableOrder order)
    {
        var keys = OrderKeys(order);
        int n = order.By.Count;
        var others = order.Separate.Where(name => !order.By.Contains(name)).Select(ResolveColumn).ToArray();
        var problems = new List<OrderProblem>();
        var seen = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (int r = 0; r < _rows.Count; r++)
        {
            if (!HasData(r)) continue;
            int blank = Enumerable.Range(0, n).FirstOrDefault(k => keys[r * n + k].IsBlank, -1);
            if (blank >= 0)
            {
                problems.Add(new OrderProblem($"Row {r + 1} has no {order.By[blank]}", r));
                continue;
            }
            if (order.Numbered && keys[r * n + n - 1].Kind != 0)
            {
                problems.Add(new OrderProblem($"Row {r + 1} has something other than a number in {order.By[^1]}", r));
                continue;
            }
            string key = string.Join('\u001F', Enumerable.Range(0, n).Select(k => keys[r * n + k])
                .Select(k => k.Kind == 0 ? "n" + k.Number.ToString("R", CultureInfo.InvariantCulture) : "t" + k.Text)
                .Concat(others.Select(c => GetCell(r, c))));
            if (!seen.TryGetValue(key, out var rows)) seen[key] = rows = new List<int>();
            rows.Add(r);
        }

        string columns = string.Join(" and ", order.By.Concat(order.Separate).Distinct());
        foreach (var rows in seen.Values.Where(rows => rows.Count > 1))
        {
            string which = rows.Count == 2 ? $"{rows[0] + 1} and {rows[1] + 1}"
                : string.Join(", ", rows.Take(3).Select(r => r + 1)) + (rows.Count > 3 ? "..." : string.Empty);
            problems.Add(new OrderProblem($"Rows {which} have the same {columns}", rows[1], Tie: true));
        }
        problems.Sort((a, b) => a.Row.CompareTo(b.Row));
        return problems;
    }

    private (int Generation, TableOrder Order, int Count)? _outOfPlace;

    /// <summary><see cref="RowsOutOfPlace"/>, worked out once until something changes.</summary>
    internal int CountOutOfPlace(TableOrder order)
    {
        if (_outOfPlace is not { } known || known.Generation != _generation || !known.Order.Equals(order))
            _outOfPlace = known = (_generation, order, RowsOutOfPlace(order));
        return known.Count;
    }

    /// <summary>The names a column goes round in, twelve months or seven weekdays, or null if it holds neither.</summary>
    internal IReadOnlyList<string>? CycleOf(int column)
    {
        var texts = Enumerable.Range(0, _rows.Count).Where(HasData).Select(r => OrderKey(r, column)).Where(k => !k.IsBlank).ToList();
        return texts.Count == 0 ? null
            : texts.Count(k => CalendarNames.IsMonth(k.Text)) * 2 > texts.Count ? CalendarNames.MonthNames
            : texts.Count(k => CalendarNames.IsWeekday(k.Text)) * 2 > texts.Count ? CalendarNames.WeekdayNames
            : null;
    }

    /// <summary>True if the column holds words that recur, so that each may be a sequence of its own, as accounts are.</summary>
    internal bool HoldsGroups(int column)
    {
        if (WhyNotOrderBy(column) != null || _columnFormulaCounts[column] > 0) return false;
        var keys = Enumerable.Range(0, _rows.Count).Where(HasData).Select(r => OrderKey(r, column)).ToList();
        int distinct = keys.Select(k => k.Text).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return keys.Count > 0 && keys.All(k => k.Kind == 1) && distinct > 1 && distinct < keys.Count;
    }

    /// <summary>The rows in the order that formulas go through them: from the first, even where the last is shown first.</summary>
    private List<int> RowsAsCounted(TableOrder order, SortKey[] keys)
    {
        var forward = order with { LastFirst = false };
        var rows = Enumerable.Range(0, _rows.Count).Where(HasData).ToList();
        rows.Sort((a, b) => CompareRows(forward, keys, a, b));
        return rows;
    }

    private (int Generation, TableOrder Order, OrderExample? Example)? _orderExample;

    /// <summary><see cref="ExampleOf"/> for the functions the table uses, worked out once until something changes.</summary>
    internal OrderExample? ExampleOf(TableOrder order)
    {
        if (_orderExample is not { } known || known.Generation != _generation || !known.Order.Equals(order))
            _orderExample = known = (_generation, order, ExampleOf(order, FunctionsForExample()));
        return known.Example;
    }

    /// <summary>
    /// What an order would mean to functions such as LAG, said with two of the table's own rows: whoever knows the data
    /// sees at once whether that is the row they mean. Null when no row has another before it.
    /// </summary>
    /// <param name="prefer">
    /// The row to speak of if possible. Otherwise it is one where the order differs from what is seen in the grid, as
    /// that is where it can be wrong.
    /// </param>
    internal OrderExample? ExampleOf(TableOrder order, IReadOnlyList<string> functions, int prefer = -1)
    {
        if (functions.Count == 0) return null;
        bool lag = functions.Contains("LAG", StringComparer.OrdinalIgnoreCase);
        bool next = !lag && functions.Contains("LEAD", StringComparer.OrdinalIgnoreCase);

        var keys = OrderKeys(order);
        int n = order.By.Count;
        var rows = RowsAsCounted(order, keys);
        rows.RemoveAll(r => Enumerable.Range(0, n).Any(k => keys[r * n + k].IsBlank)); // nobody knows yet where these go
        if (next) rows.Reverse();

        var separate = order.Separate.Select(ResolveColumn).Where(c => c >= 0).ToArray();
        var last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // of each group
        (int Row, int Other)? wanted = null, telling = null, any = null;
        foreach (int r in rows)
        {
            string group = string.Join('\u001F', separate.Select(c => GetCell(r, c)));
            if (last.TryGetValue(group, out int other))
            {
                any ??= (r, other);
                if (other != (next ? r + 1 : r - 1)) telling ??= (r, other);
                if (r == prefer) wanted = (r, other);
            }
            last[group] = r;
        }
        if ((wanted ?? telling ?? any) is not { } found) return null;

        int label = LabelColumn(order);
        string row = NameFor(found.Row), beside = NameFor(found.Other);
        return new OrderExample(found.Row, lag ? $"For {row}, the previous row is {beside}."
            : next ? $"For {row}, the next row is {beside}."
            : $"{char.ToUpperInvariant(row[0])}{row[1..]} comes right after {beside}.");

        string NameFor(int r)
        {
            var columns = order.By.Select(ResolveColumn).Where(c => c >= 0 && !(order.Numbered && c == ResolveColumn(order.By[^1])));
            if (label >= 0) columns = columns.Append(label);
            string name = string.Join(" ", columns.Select(c => GetDisplay(r, c).ReplaceLineEndings(" ")).Where(text => text.Length > 0));
            if (name.Length > 50) name = name[..50] + "...";
            return name.Length == 0 ? $"row {r + 1:N0}" : $"{name} (row {r + 1:N0})";
        }
    }

    /// <summary>A column of names to know the rows by, when those they go by have none, as dates don't; -1 if there is no need or none.</summary>
    private int LabelColumn(TableOrder order)
    {
        var rows = Enumerable.Range(0, _rows.Count).Where(HasData).Take(GuessRows).ToList();
        bool IsLabel(int c) => c >= 0 && Weigh(c, rows) is { IsText: true, Distinct: > 1 };
        if (order.By.Where(name => !order.IsSeparate(name)).Any(name => IsLabel(ResolveColumn(name)))) return -1;

        var used = order.By.Concat(order.Separate).Select(ResolveColumn).ToHashSet();
        return Enumerable.Range(0, _columns.Count)
            .Where(c => c != IdColumn && !used.Contains(c) && !IsSharedList(c) && !IsMultiLink(c) && _columnFormulaCounts[c] == 0)
            .Take(GuessColumns).Where(IsLabel).DefaultIfEmpty(-1).First();
    }

    /// <summary>
    /// The first row whose group differs from the one before it, and that one, for asking whether the rows go straight on:
    /// "What comes before January 2025?" Null when there is no such row.
    /// </summary>
    internal (string Row, string Before)? OrderBoundary(TableOrder order, IReadOnlyList<string> groups)
    {
        var rows = RowsAsCounted(order, OrderKeys(order));
        var columns = groups.Select(ResolveColumn).Where(c => c >= 0).ToList();
        var shown = groups.Concat(order.By).Distinct(StringComparer.OrdinalIgnoreCase).Select(ResolveColumn).Where(c => c >= 0).ToList();
        string Show(int r) => string.Join(" ", shown.Select(c => GetDisplay(r, c)));
        for (int i = 1; i < rows.Count; i++)
            if (columns.Any(c => !GetCell(rows[i], c).Equals(GetCell(rows[i - 1], c), StringComparison.OrdinalIgnoreCase)))
                return (Show(rows[i]), Show(rows[i - 1]));
        return null;
    }
}