using System.Globalization;

namespace Exceler;

/// <summary>
/// The table behind a <see cref="GridEditor"/>: plain data with no UI. Columns and rows are added
/// from code. Cell text may contain line breaks; they are stored as '\n'.
/// </summary>
/// <remarks>
/// <para>
/// Each cell stores its <em>source</em>: exactly what the user typed. A source starting with a single '=' is a
/// formula (see <see cref="FormulaSyntax"/>); anything else is literal text, with "==" escaping a leading '='.
/// <see cref="GetSource"/> and <see cref="SetCell"/> work with source; <see cref="GetCell"/> returns what the cell
/// shows, which for a formula is its computed result.
/// </para>
/// <para>
/// Formulas refer to other columns of the same row by name, so a column can mix formula and literal cells.
/// Results are computed on demand and cached per row. A formula that depends on itself shows #CYCLE! instead
/// of looping.
/// </para>
/// <para>
/// Analytic functions (RUNNING_SUM, LAG, RANK, ...) look at other rows. Each distinct call is computed once for
/// the whole table, as a vector, the first time any row needs it. Any change to the table bumps a generation counter
/// that discards those vectors and, lazily, every cached row that used one; rows that used none keep their cache.
/// LAG and LEAD are computed row by row when it is known which order the rows go in (the table declares it, see
/// <see cref="TableOrder"/>, or the call has ORDER BY), so that a column can build on its own earlier rows.
/// </para>
/// </remarks>
public sealed partial class GridModel
{
    public const int MinColumnWidth = 20;
    public const int MinRowHeight = 10;

    private readonly List<GridColumn> _columns = new();
    private readonly List<List<string>> _rows = new();       // cell source text
    private readonly List<int> _rowHeights = new();          // pixels; 0 = automatic (fits the text)
    private readonly List<int> _rowLines = new();            // most lines in any cell of a row WITHOUT formulas; a row with formulas measures itself when evaluated
    private readonly List<int> _formulaCounts = new();       // formula cells in each row
    private readonly List<int> _columnFormulaCounts = new(); // formula cells in each column
    private readonly List<RowResult?> _results = new();      // computed cells of each row; null = not computed yet
    private readonly FormulaEngine _engine = new();
    private readonly Dictionary<CallNode, AnalyticVector> _vectors = new(ReferenceEqualityComparer.Instance);
    private readonly List<CallNode> _computing = new();      // calls being computed, outermost first
    private readonly Dictionary<CallNode, FormulaValue> _cycles = new(ReferenceEqualityComparer.Instance); // calls reached again while being computed
    private int _generation;                                 // bumped by every change that can alter an analytic result
    private RowScope? _evalScope;                            // reused to evaluate one row at a time
    private IReadOnlyList<KeyValuePair<string, string>> _functionDefinitions = Array.Empty<KeyValuePair<string, string>>();
    private IReadOnlyList<KeyValuePair<string, string>> _sharedDefinitions = Array.Empty<KeyValuePair<string, string>>();
    private Dictionary<string, int>? _exactNames;            // header -> column, rebuilt when columns change
    private Dictionary<string, int>? _foldedNames;           // the same, ignoring case
    private TableLinks? _links;                              // the tables LookupByID can see; null = only this one
    private bool _usedLookups;                               // some result here has looked at another row by ID
    private int _seenVersion;                                // the TableLinks.Version those results were computed at
    private int _updateDepth;
    private bool _pendingColumns;
    private bool _pendingColumnSchema;
    private int _pendingFirstRow = int.MaxValue;

    /// <summary>Rows or columns were added/removed, or a row height / column width changed.</summary>
    public event EventHandler<StructureChangedEventArgs>? StructureChanged;

    /// <summary>The source of one cell changed. Other formula cells in the same row may have changed with it.</summary>
    public event EventHandler<CellChangedEventArgs>? CellChanged;

    private RowView? _view;

    /// <summary>The sort and filter the grid shows this table with. Not saved.</summary>
    public RowView View => _view ??= new RowView(this);

    public IReadOnlyList<GridColumn> Columns => _columns;
    public int ColumnCount => _columns.Count;
    public int RowCount => _rows.Count;

    /// <summary>
    /// Batch many Add* calls so listeners are notified once, at EndUpdate.
    /// Strongly recommended when loading more than a few hundred rows.
    /// </summary>
    public void BeginUpdate() => _updateDepth++;

    public void EndUpdate()
    {
        if (_updateDepth > 0) _updateDepth--;
        if (_updateDepth > 0) return;
        if (!_pendingColumns && _pendingFirstRow == int.MaxValue) return;

        var args = new StructureChangedEventArgs(_pendingColumns, _pendingFirstRow, _pendingColumnSchema);
        _pendingColumns = false;
        _pendingColumnSchema = false;
        _pendingFirstRow = int.MaxValue;
        StructureChanged?.Invoke(this, args);
    }

    private void RaiseStructureChanged(bool columns, int firstRow, bool columnSchema = false)
    {
        _suggested = null; // it goes by names, formats and validations as well as by what is in the cells
        if (_updateDepth > 0)
        {
            _pendingColumns |= columns;
            _pendingColumnSchema |= columnSchema;
            _pendingFirstRow = Math.Min(_pendingFirstRow, firstRow);
            return;
        }
        StructureChanged?.Invoke(this, new StructureChangedEventArgs(columns, firstRow, columnSchema));
    }

    public int AddColumn(string header, int width = 120)
    {
        InsertColumn(_columns.Count, header, width);
        return _columns.Count - 1;
    }

    public void InsertColumn(int index, string header, int width = 120)
    {
        if (index < 0 || index > _columns.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (string.IsNullOrWhiteSpace(header))
            throw new ArgumentException("Column header cannot be empty.", nameof(header));

        _columns.Insert(index, new GridColumn(header, Math.Max(MinColumnWidth, width)));
        _columnFormulaCounts.Insert(index, 0);
        foreach (var row in _rows) row.Insert(index, string.Empty);
        _exactNames = _foldedNames = null;
        RecountAll();
        _view?.ColumnInserted(index);

        // A new name can make a formula's reference resolve where it used to be #NAME?.
        int firstChangedRow = RefreshFormulaRows();
        RaiseStructureChanged(true, firstChangedRow, columnSchema: true);
    }

    public void RemoveColumn(int column)
    {
        if (column < 0 || column >= _columns.Count)
            throw new ArgumentOutOfRangeException(nameof(column));

        _rowOrder = _rowOrder?.Without(_columns[column].Header);
        _columns.RemoveAt(column);
        _columnFormulaCounts.RemoveAt(column);
        _exactNames = _foldedNames = null;

        int firstChangedRow = int.MaxValue;
        for (int r = 0; r < _rows.Count; r++)
        {
            _rows[r].RemoveAt(column);
            int lines = _rowLines[r];
            _formulaCounts[r] = 0;
            _results[r] = null;
            _rowLines[r] = CountSourceLines(r);
            if (_rowLines[r] != lines && firstChangedRow == int.MaxValue)
                firstChangedRow = r;
        }
        RecountAll(); // a row may have become unused, or stopped being so
        Touch();
        if (_formulaCounts.Any(n => n > 0)) firstChangedRow = 0; // results, and so row heights, may have changed anywhere
        _view?.ColumnRemoved(column);

        RaiseStructureChanged(true, firstChangedRow, columnSchema: true);
    }

    /// <summary>
    /// Renames a column. Formulas name columns, so every formula that refers to this one is rewritten to use the
    /// new name (spacing and everything else the user typed is left alone).
    /// </summary>
    public void RenameColumn(int column, string header)
    {
        if (column < 0 || column >= _columns.Count)
            throw new ArgumentOutOfRangeException(nameof(column));
        if (string.IsNullOrWhiteSpace(header))
            throw new ArgumentException("Column header cannot be empty.", nameof(header));
        if (_columns[column].Header == header) return;

        // Names are resolved against the old headers, so the rewrite happens before the header changes.
        RenameInValidations(column, header);
        RenameInValues(column, header);
        bool rewritten = Links.RewriteLookups(this, column, header);
        for (int c = 0; c < _columns.Count; c++)
        {
            var rules = _columns[c];
            string? formula = rules.Formula == null ? null : FormulaRewriter.RenameColumn(rules.Formula, ResolveColumn, column, header);
            string? start = rules.Default is { } d && FormulaSyntax.IsFormula(d)
                ? FormulaRewriter.RenameColumn(d, ResolveColumn, column, header)
                : rules.Default;
            if (formula == rules.Formula && start == rules.Default) continue;
            _columns[c] = rules with { Formula = formula, Default = start };
            rewritten = true;
        }
        var rewrites = new Dictionary<string, string>(StringComparer.Ordinal); // identical formulas are rewritten once
        for (int r = 0; r < _rows.Count; r++)
        {
            if (_formulaCounts[r] == 0) continue;
            var cells = _rows[r];
            for (int c = 0; c < cells.Count; c++)
            {
                string source = cells[c];
                if (!FormulaSyntax.IsFormula(source)) continue;

                if (!rewrites.TryGetValue(source, out string? updated))
                {
                    updated = FormulaRewriter.RenameColumn(source, ResolveColumn, column, header);
                    rewrites[source] = updated;
                }
                if (updated != source)
                {
                    cells[c] = updated;
                    rewritten = true;
                }
            }
        }

        string oldHeader = _columns[column].Header;
        _columns[column] = _columns[column] with { Header = header };
        _rowOrder = _rowOrder?.WithRenamed(oldHeader, header);
        _exactNames = _foldedNames = null;
        foreach (var table in Links.Tables)
            table.RenameBacklinkColumn(TableName, oldHeader, header);
        RecountAll();

        int firstChangedRow = RefreshFormulaRows();
        // Rewritten formulas make older undo entries (which hold the old names) unreliable, so treat it as a schema change.
        RaiseStructureChanged(true, firstChangedRow, columnSchema: rewritten);
    }

    /// <summary>Adds a row. Missing values become empty strings, extra values are ignored.</summary>
    public int AddRow(params string[] values)
    {
        InsertRow(_rows.Count, values);
        return _rows.Count - 1;
    }

    /// <summary>Inserts a row before <paramref name="index"/> (RowCount adds at the end). Values are treated as in <see cref="AddRow"/>.</summary>
    public void InsertRow(int index, params string[] values)
    {
        if (index < 0 || index > _rows.Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        var row = new List<string>(_columns.Count);
        for (int c = 0; c < _columns.Count; c++)
        {
            string text = c < values.Length && values[c] != null
                ? TextLines.NormalizeNewlines(values[c])
                : string.Empty;
            row.Add(text);
        }

        bool inMiddle = index < _rows.Count;
        _rows.Insert(index, row);
        _rowHeights.Insert(index, 0);
        _formulaCounts.Insert(index, 0);
        _results.Insert(index, null);
        _rowLines.Insert(index, 1);
        for (int c = 0; c < row.Count; c++)
            row[c] = IsBacklinks(c) ? string.Empty : NormalizeCell(index, c, row[c]);
        Count(index);
        _view?.RowInserted(index);
        Touch(); // a new row changes every total, rank and neighbour
        // In the middle of a table with formulas, the rows that moved may now show other results.
        RaiseStructureChanged(false, inMiddle && _formulaCounts.Any(n => n > 0) ? 0 : index);
    }

    public void SetColumnWidth(int column, int width)
    {
        int w = Math.Max(MinColumnWidth, width);
        if (_columns[column].Width == w) return;
        _columns[column] = _columns[column] with { Width = w };
        RaiseStructureChanged(true, int.MaxValue);
    }

    /// <summary>Sets how a column is shown, or null for plain text. No cell is changed.</summary>
    public void SetColumnFormat(int column, ColumnFormat? format)
    {
        if (_columns[column].Format == format) return;
        _columns[column] = _columns[column] with { Format = format };
        if (format?.IsBacklinks == true)
        {
            // Nothing is stored in such a column.
            _columns[column] = _columns[column] with { Formula = null, Default = null };
            foreach (var cells in _rows) cells[column] = string.Empty;
            RecountAll();
        }
        else if (format?.IsMutual == true)
        {
            _columns[column] = _columns[column] with { Formula = null, Default = null };
            RecountAll();
        }
        RefreshFormulaRows();
        RaiseStructureChanged(true, int.MaxValue);
    }

    /// <summary>Pixel height set for a row, or 0 when the row sizes itself to its text.</summary>
    public int GetRowHeight(int row) => _rowHeights[row];

    /// <summary>Sets a fixed row height in pixels. Pass 0 (or less) to go back to automatic height.</summary>
    public void SetRowHeight(int row, int height)
    {
        int h = height <= 0 ? 0 : Math.Max(MinRowHeight, height);
        if (_rowHeights[row] == h) return;
        _rowHeights[row] = h;
        RaiseStructureChanged(false, row);
    }

    /// <summary>The number of text lines in the row's tallest cell, as displayed (at least 1).</summary>
    public int GetRowLines(int row) => _formulaCounts[row] == 0 ? _rowLines[row] : ResultsFor(row).Lines;

    // ── cells ───────────────────────────────────────────────────────────

    /// <summary>What the cell shows: a literal's text (minus the escaping '=' of "=="), or a formula's result.</summary>
    public string GetCell(int row, int column)
    {
        if (IsSharedList(column)) return SharedValue(row, column);
        string source = GetEffectiveSource(row, column);
        if (!FormulaSyntax.IsFormula(source))
            return FormulaSyntax.LiteralDisplay(source);
        return ResultsFor(row).Cells[column].Display ?? string.Empty;
    }

    /// <summary>
    /// What the grid draws: <see cref="GetCell"/> with the column's format applied. Only for the screen; formulas, SQL,
    /// saving and export use the unformatted value.
    /// </summary>
    public string GetDisplay(int row, int column, CultureInfo? culture = null)
    {
        if (IsBacklinks(column)) return BacklinkText(row, column);
        string text = GetCell(row, column);
        if (_columns[column].Format is not { } format) return text;

        culture ??= CultureInfo.CurrentCulture;
        if (format.IsLink)
            return DescribeLink(row, column).Text;
        if (format.IsFunction)
            return text.Length == 0 || GetCellError(row, column) != null ? text : ApplyDisplayFunction(format.Format, text).Display;
        return IsFormula(row, column) && ResultsFor(row).Cells[column].Number is { } number
            ? format.ShowNumber(number, text, culture)
            : format.Show(text, culture);
    }

    // What display functions made of values. A function sees only its argument, so this holds until functions change.
    private readonly Dictionary<(string Function, string Value), (string Display, string? Error)> _displayed = new();

    /// <summary>True if a column can be shown through this function: a working custom one that takes one value.</summary>
    internal bool CanFormatWith(string name) =>
        _engine.Functions.TryGet(name, out var function) && function.Error == null &&
        function.Parameters.Count == 1 && !function.UsesAnalytics;

    /// <summary>What a display function makes of a value, with the explanation when it fails.</summary>
    internal (string Display, string? Error) ApplyDisplayFunction(string name, string value)
    {
        if (_displayed.TryGetValue((name, value), out var known)) return known;

        (string Display, string? Error) result;
        if (!CanFormatWith(name))
            result = (value, $"{name} is not a custom function that takes one value"); // shown unformatted
        else
        {
            var literal = FormulaValue.ParseLiteral(value);
            FormulaNode argument = literal.Kind == FormulaValue.Kinds.Number && literal.TryGetNumber(out double n)
                ? new NumberNode(n)
                : new TextNode(value);
            var scope = new RowScope(this);
            scope.Reset(0);
            var output = scope.Evaluate(new CallNode(name, new[] { argument }));
            result = (output.ToDisplay(), output.IsError ? output.Detail : null);
        }

        if (_displayed.Count >= 10_000) _displayed.Clear();
        _displayed[(name, value)] = result;
        return result;
    }

    /// <summary>What was typed into the cell. This is what gets saved, edited, undone and copied between cells.</summary>
    public string GetSource(int row, int column) => _rows[row][column];

    /// <summary>How many cells of the column hold a formula.</summary>
    public int GetFormulaCount(int column) => _columnFormulaCounts[column];

    /// <summary>True when the cell holds a formula (even one that fails to evaluate).</summary>
    public bool IsFormula(int row, int column) => FormulaSyntax.IsFormula(GetEffectiveSource(row, column));

    /// <summary>For a formula cell that shows an error (#NAME?, #DIV/0!, ...), an explanation; otherwise null.</summary>
    public string? GetCellError(int row, int column) =>
        IsFormula(row, column) ? ResultsFor(row).Cells[column].Error : null;

    /// <summary>True for a formula that shows #SQL?, because a query it depends on has not been run yet. Nothing is wrong with it.</summary>
    internal bool IsWaiting(int row, int column) =>
        GetCellError(row, column) != null && GetCell(row, column) == FormulaErrors.SqlWaiting;

    /// <summary>
    /// Calculates every formula and validation afresh, without telling anyone, so that each SQL() query without an answer is
    /// noted as waiting. Call <see cref="ForgetResults"/> afterwards to have the table shown again.
    /// </summary>
    internal void CalculateAll()
    {
        RefreshFormulaRows();
        for (int r = 0; r < _rows.Count; r++)
            if (_formulaCounts[r] > 0)
                ResultsFor(r);
        foreach (var (name, _) in _values)
            EvaluateValue(name);
        _report = null;
        GetValidationReport();
    }

    /// <summary>Sets the cell's source text (a formula if it starts with a single '=').</summary>
    public void SetCell(int row, int column, string value)
    {
        value = TextLines.NormalizeNewlines(value ?? string.Empty);
        var cells = _rows[row];
        if (IsBacklinks(column)) return; // it shows what other rows hold
        value = NormalizeCell(row, column, value);
        if (cells[column] == value) return;

        Uncount(row);
        cells[column] = value;
        Count(row);
        Touch();

        CellChanged?.Invoke(this, new CellChangedEventArgs(row, column));
    }

    /// <summary>
    /// Gives every blank cell of a column its own literal value from <paramref name="value"/>. Listeners are told once,
    /// not cell by cell, so this stays quick on large tables. Returns true if any cell was blank.
    /// </summary>
    internal bool FillBlankCells(int column, Func<int, string?> value)
    {
        int first = int.MaxValue;
        for (int r = 0; r < _rows.Count; r++)
        {
            var cells = _rows[r];
            if (!string.IsNullOrWhiteSpace(cells[column])) continue;
            if (value(r) is not { } text) continue; // worked out before the row's formulas are taken out of the counts

            Uncount(r);
            cells[column] = text;
            Count(r);
            first = Math.Min(first, r);
        }
        if (first == int.MaxValue) return false;

        Touch();
        RaiseStructureChanged(false, first);
        return true;
    }

    /// <summary>How many formula cells (across all rows) refer to the column; used to warn before dropping it.</summary>
    public int CountFormulasReferencing(int column)
    {
        var memo = new Dictionary<string, bool>(StringComparer.Ordinal);
        int count = 0;
        for (int r = 0; r < _rows.Count; r++)
        {
            if (_formulaCounts[r] == 0) continue;
            for (int c = 0; c < _columns.Count; c++)
            {
                string source = GetEffectiveSource(r, c);
                if (!FormulaSyntax.IsFormula(source)) continue;
                if (!memo.TryGetValue(source, out bool refers))
                {
                    refers = _engine.GetFormula(source).References.Any(name => ResolveColumn(name) == column);
                    memo[source] = refers;
                }
                if (refers) count++;
            }
        }
        return count;
    }

    // ── lookups by ID ───────────────────────────────────────────────────

    internal TableLinks Links
    {
        get
        {
            // On its own, a table can still look up its own rows. This happens in the middle of a calculation, so it must
            // not notify anyone: a listener that read a cell now would restart the calculation underneath us.
            return _links ??= TableLinks.Alone(this);
        }
    }

    /// <summary>The column that holds the rows' IDs, or -1.</summary>
    internal int IdColumn => _columns.FindIndex(c => RowIds.IsIdColumn(c.Header));

    /// <summary>Sets which tables this one can see; call <see cref="ForgetResults"/> once every table has been told.</summary>
    internal void SetLinks(TableLinks? links) => _links = links;

    /// <summary>The set of visible tables changed: recalculate, and let the grid know.</summary>
    internal void ForgetResults()
    {
        _usedLookups = false;
        if (RefreshFormulaRows() == 0)
            RaiseStructureChanged(false, 0);
    }

    /// <summary>Drops results that looked at other rows by ID, if any table has changed since they were computed.</summary>
    private void SyncLookups()
    {
        if (!_usedLookups || _seenVersion == _links!.Version) return;
        _seenVersion = _links.Version;
        for (int r = 0; r < _results.Count; r++)
            _results[r] = null;
        _vectors.Clear();
        _refusedOffsets = null;
        _valueCache.Clear();
        _generation++;
    }

    /// <summary>Stays the same for as long as the table is sure to show the same, so that a search needn't be repeated.</summary>
    internal (int, int, int) ShownStamp
    {
        get
        {
            SyncLookups();
            return (_generation, _links?.Version ?? 0, View.Stamp);
        }
    }

    private FormulaValue LookupValue(string id, string columnName)
    {
        if (string.IsNullOrWhiteSpace(id)) return default;

        var links = Links;
        if (!_usedLookups)
        {
            _usedLookups = true;
            _seenVersion = links.Version;
        }

        if (links.Find(id) is not { } target)
            return FormulaValue.Error(FormulaErrors.NotAvailable, $"No row has the ID '{id}'");
        if (target.Table is not { } table)
            return FormulaValue.Error(FormulaErrors.Value, $"More than one row has the ID '{id}'");

        int column = table.ResolveColumn(columnName);
        if (column < 0)
            return FormulaValue.Error(FormulaErrors.Name, $"{table.DescribeUnknownColumn(columnName)} in the table that row is in");

        if (table.IsSharedList(column)) return FormulaValue.ParseLiteral(table.SharedValue(target.Row, column));
        string source = table.GetEffectiveSource(target.Row, column);
        if (!FormulaSyntax.IsFormula(source))
            return FormulaValue.ParseLiteral(FormulaSyntax.LiteralDisplay(source));

        if (!links.Enter(table, target.Row, column))
            return FormulaValue.Error(FormulaErrors.Cycle, $"Circular reference through LookupByID, at column '{table._columns[column].Header}'");
        try
        {
            var scope = new RowScope(table); // its own scope: the table may be in the middle of calculating another row
            scope.Reset(target.Row);
            return scope.Cell(column);
        }
        finally
        {
            links.Leave(table, target.Row, column);
        }
    }

    internal void CollectLookupRewrites(GridModel renamed, int column, string newName, bool nameIsElsewhere,
        List<(GridModel Table, int Row, int Column, string Source)> edits)
    {
        var scope = new RowScope(this);

        // The formula with its lookups of the renamed column rewritten, judging by the IDs found on row r (-1: none).
        string Rewrite(string source, int r)
        {
                string updated = source;
                // Right to left, so the positions still to be used stay correct.
                foreach (var lookup in _engine.GetFormula(source).Lookups.OrderByDescending(l => l.ColumnStart))
                {
                    if (renamed.ResolveColumn(lookup.Column) != column) continue;

                    TableLinks.Target? target = null;
                    if (r >= 0)
                    {
                        scope.Reset(r);
                        var id = scope.Evaluate(lookup.Id);
                        if (!id.IsError && !id.IsBlank) target = Links.Find(id.ToDisplay());
                    }
                    bool reads = target?.Table is { } table ? table == renamed : !nameIsElsewhere;
                    if (reads)
                        updated = updated[..lookup.ColumnStart] + FormulaSyntax.QuoteColumnName(newName) + updated[lookup.ColumnEnd..];
                }
                return updated;
        }

        for (int r = 0; r < _rows.Count; r++)
        {
            if (_formulaCounts[r] == 0) continue;
            for (int c = 0; c < _rows[r].Count; c++)
            {
                string source = _rows[r][c];
                if (!FormulaSyntax.IsFormula(source)) continue;
                string updated = Rewrite(source, r);
                if (updated != source)
                    edits.Add((this, r, c, updated));
            }
        }

        // A column formula is listed as row -1.
        for (int c = 0; c < _columns.Count; c++)
        {
            if (_columns[c].Formula is not { } formula) continue;
            int follower = Enumerable.Range(0, _rows.Count).Where(r => FollowsColumnFormula(r, c)).DefaultIfEmpty(-1).First();
            string updated = Rewrite(formula, follower);
            if (updated != formula)
                edits.Add((this, -1, c, updated));
        }
    }

    /// <summary>Swaps one formula's text for another; call <see cref="FormulasRewritten"/> afterwards.</summary>
    internal void ReplaceFormula(int row, int column, string source)
    {
        if (row < 0)
        {
            _columns[column] = _columns[column] with { Formula = source };
            return;
        }
        _rows[row][column] = source;
        _results[row] = null;
    }

    internal void FormulasRewritten()
    {
        RecountAll();
        int first = RefreshFormulaRows();
        RaiseStructureChanged(false, first, columnSchema: true); // older undo entries hold the old names
    }

    // ── custom functions ────────────────────────────────────────────────

    /// <summary>
    /// The table's custom functions as (name, definition) pairs, sorted by name. A definition reads
    /// <c>price, cost =&gt; (price - cost) / price</c>.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> FunctionDefinitions => _functionDefinitions;

    /// <summary>The functions borrowed from the shared library (see <see cref="SetSharedFunctionDefinitions"/>).</summary>
    internal IReadOnlyList<KeyValuePair<string, string>> SharedFunctionDefinitions => _sharedDefinitions;

    /// <summary>
    /// Every function a formula in this table can call: its own, plus the shared library's (see <see cref="FunctionLibrary"/>)
    /// except those the table has redefined. Used for help and suggestions; only <see cref="FunctionDefinitions"/> is saved.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> EffectiveFunctionDefinitions { get; private set; } =
        Array.Empty<KeyValuePair<string, string>>();

    /// <summary>
    /// Replaces the table's custom functions. Every definition is kept as given (so nothing is lost on save), even
    /// one that is invalid; the returned list describes each problem, and an invalid function shows #NAME? when called.
    /// </summary>
    public IReadOnlyList<string> SetFunctionDefinitions(IEnumerable<KeyValuePair<string, string>> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        var list = definitions
            .Select(d => new KeyValuePair<string, string>(d.Key, TextLines.NormalizeNewlines(d.Value ?? string.Empty)))
            .OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Key, StringComparer.Ordinal)
            .ToList();

        _functionDefinitions = list;
        var problems = RebuildFunctions();

        if (DependsOnFunctions)
        {
            RefreshFormulaRows();
            RaiseStructureChanged(false, 0); // results (and perhaps row heights) changed; relayout and repaint
        }
        return problems;
    }

    /// <summary>
    /// Sets the functions this table borrows from the shared library. They are not part of the table (they are not saved with
    /// it or shown in its text); a function the table defines itself takes precedence over a shared one of the same name.
    /// Nothing happens when the library hasn't changed.
    /// </summary>
    public void SetSharedFunctionDefinitions(IEnumerable<KeyValuePair<string, string>> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        var list = definitions
            .Select(d => new KeyValuePair<string, string>(d.Key, TextLines.NormalizeNewlines(d.Value ?? string.Empty)))
            .ToList();
        if (list.SequenceEqual(_sharedDefinitions)) return;

        _sharedDefinitions = list;
        RebuildFunctions();

        if (DependsOnFunctions)
        {
            RefreshFormulaRows();
            RaiseStructureChanged(false, 0);
        }
    }

    private bool DependsOnFunctions => _validations.Count > 0 || _values.Count > 0 || _formulaCounts.Any(n => n > 0);

    /// <summary>Rebuilds the table of callable functions from the table's own and the shared ones. Returns the problems with the table's own.</summary>
    private List<string> RebuildFunctions()
    {
        var ownNames = new HashSet<string>(_functionDefinitions.Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
        var effective = _functionDefinitions
            .Concat(_sharedDefinitions.Where(d => !ownNames.Contains(d.Key)))
            .OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Key, StringComparer.Ordinal)
            .ToList();

        var problems = new List<string>();
        _engine.Functions = FunctionTable.Build(effective, problems);
        EffectiveFunctionDefinitions = effective;
        _evalScope = null; // its evaluator holds the old function table
        _displayed.Clear();

        // Problems with a shared function are for whoever maintains the library to see (the call says so); report only the table's own.
        return problems
            .Where(p => ownNames.Any(n => p.StartsWith($"Function '{n}':", StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    // ── evaluation ──────────────────────────────────────────────────────

    /// <summary>The outcome of one formula cell as shown: its text and, if it is an error, the explanation.</summary>
    private readonly record struct CellResult(string? Display, string? Error, double? Number);

    /// <summary>The computed cells of one row, and what it takes for them to stay valid.</summary>
    private sealed class RowResult
    {
        public RowResult(CellResult[] cells, bool usesAnalytics, int generation, int lines)
        {
            Cells = cells;
            UsesAnalytics = usesAnalytics;
            Generation = generation;
            Lines = lines;
        }

        public CellResult[] Cells { get; }

        /// <summary>True if the row looked at other rows, so changes elsewhere in the table can invalidate it.</summary>
        public bool UsesAnalytics { get; }

        public int Generation { get; }

        /// <summary>The most text lines in any cell, as displayed.</summary>
        public int Lines { get; }
    }

    /// <summary>Column for a name used in a formula: an exact match, else a case-insensitive one; -1 if none.</summary>
    internal int ResolveColumn(string name)
    {
        if (_exactNames == null || _foldedNames == null)
        {
            _exactNames = new Dictionary<string, int>(StringComparer.Ordinal);
            _foldedNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _columns.Count; i++)
            {
                _exactNames.TryAdd(_columns[i].Header, i);
                _foldedNames.TryAdd(_columns[i].Header, i);
            }
        }

        if (_exactNames.TryGetValue(name, out int index)) return index;
        return _foldedNames.TryGetValue(name, out index) ? index : -1;
    }

    /// <summary>
    /// The explanation for a name that is not a column. A function written without its parentheses, or a typo close to a
    /// real column, gets a pointer to what was probably meant.
    /// </summary>
    internal string DescribeUnknownColumn(string name)
    {
        string message = $"Unknown column '{name}'";
        if (FunctionCatalog.TryGet(name, out var info))
            return $"{message}. {info.Name} is a function; write it as {info.Signature}";
        if (_engine.Functions.TryGet(name, out var custom))
            return $"{message}. {custom.Name} is a custom function; write it as {custom.Usage}";

        string hint = FunctionCatalog.DidYouMean(name, _columns.Select(c => c.Header).Concat(_values.Select(v => v.Key)));
        if (hint.Length > 0) return message + "." + hint;
        if (!FormulaSyntax.LooksLikeAddress(name)) return message;

        // The column that the letter would have been, if there is one, makes the best example.
        int column = name.TakeWhile(char.IsAsciiLetter).Aggregate(0, (n, c) => n * 26 + char.ToUpperInvariant(c) - 'A' + 1) - 1;
        string example = FormulaSyntax.QuoteColumnName(column < _columns.Count ? _columns[column].Header : "Amount");
        return $"{message}. Cells go by their column's name: {example}, or COLUMN_SUM({example}) for the total";
    }

    /// <summary>
    /// True where the cell holds what formulas take as a number, or a date in a date column: the grid puts those on the
    /// right, so that a number that is only text can be told from one.
    /// </summary>
    internal bool ShowsNumber(int row, int column)
    {
        if (IsBacklinks(column) || IsLink(column)) return false;
        if (IsFormula(row, column) && ResultsFor(row).Cells[column].Number != null) return true;
        string text = GetCell(row, column);
        return FormulaValue.ParseLiteral(text).Kind == FormulaValue.Kinds.Number ||
               _columns[column].Format?.IsDate == true && ColumnFormat.TryReadIso(text, out _);
    }

    /// <summary>
    /// Something changed that can alter what an analytic function says about any row: forget the computed vectors, and
    /// (lazily, by generation) every cached row that used one.
    /// </summary>
    private void Touch()
    {
        _generation++;
        if (_vectors.Count > 0) _vectors.Clear();
        _refusedOffsets = null;
        if (_inTableOrder.Count > 0)
        {
            _inTableOrder.Clear();
            _linkKeys.Clear();
        }
        if (_valueCache.Count > 0) _valueCache.Clear();
        _links?.Changed();
    }

    /// <summary>Computed cells of a row, evaluating the row's formulas if that hasn't been done since it (or what it depends on) last changed.</summary>
    private RowResult ResultsFor(int row)
    {
        SyncLookups();
        var cached = _results[row];
        if (cached != null && (!cached.UsesAnalytics || cached.Generation == _generation))
            return cached;

        var scope = _evalScope ??= new RowScope(this);
        scope.Reset(row);

        var cells = _rows[row];
        var results = new CellResult[cells.Count];
        int lines = 1;
        for (int c = 0; c < results.Length; c++)
        {
            string text;
            if (FormulaSyntax.IsFormula(GetEffectiveSource(row, c)))
            {
                var value = scope.Cell(c);
                text = value.ToDisplay();
                double? number = value.Kind == FormulaValue.Kinds.Number && value.TryGetNumber(out double n) ? n : null;
                results[c] = new CellResult(text, value.IsError ? value.Detail ?? text : null, number);
            }
            else
            {
                text = cells[c]; // a literal shows its source, give or take one escaping '='
            }
            lines = Math.Max(lines, TextLines.CountLines(text));
        }

        var computed = new RowResult(results, scope.UsedAnalytics, _generation, lines);
        _results[row] = computed;
        return computed;
    }

    /// <summary>
    /// The answer of an analytic call for the whole table. It is computed the first time any row needs it and shared by
    /// every cell whose formula contains the same call. Reaching a call that is still being computed means its argument
    /// depends on the very cells it feeds, which every affected cell reports as #CYCLE!. The exception is LAG or LEAD with
    /// ORDER BY, which may be reached again for the rows it has already done (see <see cref="OffsetVector"/>).
    /// </summary>
    private AnalyticVector GetAnalyticVector(CallNode call, AnalyticFunction function, string? ownerColumn)
    {
        SyncLookups();
        call = InTableOrder(call, function);
        if (_vectors.TryGetValue(call, out var cached)) return cached;
        if (IsComputing(call)) return AnalyticVector.Uniform(Loop());

        var scratch = new RowScope(this); // separate from the row being evaluated, which is mid-calculation
        bool rowByRow = AnalyticCompute.IsRowByRow(function, call);
        return _vectors[call] = rowByRow && RefusalOf(call) is { } refusal
            ? AnalyticVector.Uniform(FormulaValue.Error(FormulaErrors.Cycle, refusal))
            : Compute(() => rowByRow
                ? AnalyticCompute.Prepare(function, call, _rows.Count, EvaluateAt,
                    row => Compute(() => EvaluateAt(call.Args[0], row), cycle => cycle), Loop)
                : AnalyticCompute.Run(function, call, _rows.Count, EvaluateAt), AnalyticVector.Uniform);

        FormulaValue EvaluateAt(FormulaNode expression, int row)
        {
            if (_linkKeys.Contains(expression)) return LinkKey(expression, row);
            scratch.Reset(row);
            return scratch.Evaluate(expression);
        }

        // Runs part of the computation. If that reached the call itself, the outcome is the cycle, whatever the formulas
        // made of it on the way (IFERROR, for one, would hide it).
        T Compute<T>(Func<T> part, Func<FormulaValue, T> inLoop)
        {
            _computing.Add(call);
            try
            {
                T outcome = part();
                return _cycles.Remove(call, out var cycle) ? inLoop(cycle) : outcome;
            }
            finally
            {
                _computing.RemoveAt(_computing.Count - 1);
                _cycles.Remove(call);
            }
        }

        // The call was reached again too early. It and every call computed on the way are in the loop, so that the
        // answers don't depend on which of them was asked for first.
        FormulaValue Loop()
        {
            int start = _computing.FindIndex(c => ReferenceEquals(c, call));
            var members = _computing.Skip(start).ToList();

            // Looking only at earlier (or only at later) rows is fine once it is said which those are.
            bool offsets = members.All(c => AnalyticFunctions.TryGet(c.Name, out var f) && f.Kind is AnalyticKind.Lag or AnalyticKind.Lead);
            var cycle = FormulaValue.Error(FormulaErrors.Cycle, offsets && call.Order == null
                ? DescribeUnordered(call, ownerColumn)
                : DescribeLoop(call, ownerColumn));
            foreach (var member in members) _cycles[member] = cycle;
            return cycle;
        }
    }

    private bool IsComputing(CallNode call)
    {
        foreach (var other in _computing)
            if (ReferenceEquals(other, call)) return true; // CallNode is a record, so == would compare contents
        return false;
    }

    /// <summary>
    /// Forgets every computed result. Returns 0 (re-measure from the first row) when any row has formulas, since the
    /// heights of such rows depend on results; otherwise int.MaxValue.
    /// </summary>
    private int RefreshFormulaRows()
    {
        for (int r = 0; r < _results.Count; r++)
            _results[r] = null;
        Touch();
        return _formulaCounts.Any(n => n > 0) ? 0 : int.MaxValue;
    }

    /// <summary>For a row without formulas: the number of text lines in its tallest cell (at least 1).</summary>
    private int CountSourceLines(int row)
    {
        int lines = 1;
        foreach (string cell in _rows[row])
            lines = Math.Max(lines, TextLines.CountLines(cell));
        return lines;
    }

    /// <summary>
    /// Evaluates formula cells of one row at a time (reset it to move to another row). A cell is evaluated at most once
    /// per pass; reaching a cell that is still being evaluated means the formulas depend on each other in a loop, which
    /// every cell in the loop reports as #CYCLE! with the path. It also answers the row's analytic calls, using the
    /// table's shared vectors.
    /// </summary>
    private sealed class RowScope : IReferenceResolver, IAnalyticHost, ILookupHost, ISqlHost
    {
        private readonly GridModel _model;
        private readonly FormulaEvaluator _evaluator;
        private readonly List<int> _stack = new(); // columns being evaluated, outermost first
        private FormulaValue[] _values = Array.Empty<FormulaValue>();
        private byte[] _state = Array.Empty<byte>(); // 0 = not evaluated, 1 = being evaluated, 2 = done
        private int _row;

        public RowScope(GridModel model)
        {
            _model = model;
            _evaluator = model._engine.CreateEvaluator(this, this);
        }

        /// <summary>True once this row has consulted an analytic result, so it depends on other rows.</summary>
        public bool UsedAnalytics { get; private set; }

        public void Reset(int row)
        {
            _row = row;
            int n = _model._columns.Count;
            if (_values.Length != n)
            {
                _values = new FormulaValue[n];
                _state = new byte[n];
            }
            else
            {
                Array.Clear(_values);
                Array.Clear(_state);
            }
            _stack.Clear();
            UsedAnalytics = false;
        }

        /// <summary>Evaluates an expression as it stands on the current row (used to feed analytic functions).</summary>
        public FormulaValue Evaluate(FormulaNode expression)
        {
            FormulaEvaluator.BeginWork();
            return _evaluator.Eval(expression);
        }

        public FormulaValue Resolve(string name)
        {
            int column = _model.ResolveColumn(name);
            if (column >= 0) return Cell(column);
            if (!_model.HasValue(name)) return FormulaValue.Error(FormulaErrors.Name, _model.DescribeUnknownColumn(name));
            UsedAnalytics = true; // a value belongs to the whole table, so other rows can change it
            return _model.EvaluateValue(name);
        }

        public FormulaValue Lookup(string id, string column) => _model.LookupValue(id, column);

        public FormulaValue Query(SqlStatement statement) => _model.Links.Sql.Ask(statement);

        public AnalyticResult Lookup(CallNode call, AnalyticFunction function)
        {
            UsedAnalytics = true;
            string? owner = _stack.Count > 0 ? _model._columns[_stack[^1]].Header : null;
            return _model.GetAnalyticVector(call, function, owner).At(_row);
        }

        /// <summary>The value of a cell of this row: a literal is read as it is, a formula is evaluated.</summary>
        public FormulaValue Cell(int column)
        {
            if (_model.IsSharedList(column))
            {
                // Depends on another table, so the row is recalculated when anything changes.
                if (!_model._usedLookups)
                {
                    _model._usedLookups = true;
                    _model._seenVersion = _model.Links.Version;
                }
                return FormulaValue.ParseLiteral(_model.SharedValue(_row, column));
            }

            string source = _model.GetEffectiveSource(_row, column);
            if (!FormulaSyntax.IsFormula(source))
                return FormulaValue.ParseLiteral(FormulaSyntax.LiteralDisplay(source));

            if (_state[column] == 2) return _values[column];

            if (_state[column] == 1)
            {
                int start = _stack.IndexOf(column);
                var path = _stack.Skip(start).Append(column).Select(i => _model._columns[i].Header);
                return FormulaValue.Error(FormulaErrors.Cycle, "Circular reference: " + string.Join(" -> ", path));
            }

            _state[column] = 1;
            // A cell evaluated on its own gets a fresh allowance of work; one reached through a lookup shares its caller's.
            if (_stack.Count == 0 && _model._links?.IsLookingUp != true) FormulaEvaluator.BeginWork();
            _stack.Add(column);

            var parsed = _model._engine.GetFormula(source);
            var value = parsed.Root == null
                ? FormulaValue.Error(FormulaErrors.Parse, parsed.Error ?? "The formula is not valid")
                : _evaluator.Eval(parsed.Root);

            _stack.RemoveAt(_stack.Count - 1);
            _values[column] = value;
            _state[column] = 2;
            return value;
        }
    }
}
