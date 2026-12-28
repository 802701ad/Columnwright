using System.Globalization;

namespace Columnwright;

/// <summary>
/// A <see cref="GridModel"/> as the data of a grid: what its cells and headers look like, and what entering, pasting,
/// clearing and undoing do to it. One source serves a grid for every table shown in it, so that undo reaches back across
/// them. The other parts of the class are what the grid asks of rows and blocks, and what it asks while typing.
/// </summary>
internal sealed partial class TableGridSource : GridSource
{
    private GridModel _model = new();
    private readonly EditHistory _history;

    // A row whose cells have changed, which goes to its place in the table's order when the user leaves it; -1 = none.
    // Doing it any sooner would pull the row away while it is being filled in.
    private int _looseRow = -1;

    public TableGridSource()
    {
        _history = new EditHistory(_model);
        _model.StructureChanged += Model_StructureChanged;
        _model.CellChanged += Model_CellChanged;
    }

    public GridModel Model
    {
        get => _model;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(value, _model)) return;

            OnReplacing();
            _model.StructureChanged -= Model_StructureChanged;
            _model.CellChanged -= Model_CellChanged;
            _model = value;
            _history.Table = value;
            _model.StructureChanged += Model_StructureChanged;
            _model.CellChanged += Model_CellChanged;
            OnReplaced();
        }
    }

    /// <summary>A cell edit was recorded, after which nothing undone before can be redone.</summary>
    public event Action? Recorded;

    /// <summary>The columns changed in a way that the cell edits can't be taken back across, so they were forgotten.</summary>
    public event Action? HistoryLost;

    /// <summary>Shows another table, because an edit there is to be undone or redone. False if it can't be shown.</summary>
    public Func<GridModel, bool>? ShowTable { get; set; }

    /// <summary>
    /// Runs a change that the cell undo stack can't take back (a paste that adds columns), letting the owner keep a copy
    /// of the workbook to return to.
    /// </summary>
    public Action<string, Action>? RunReversibly { get; set; }

    private void Model_CellChanged(object? sender, CellChangedEventArgs e) => OnCellChanged(e.Row);

    private void Model_StructureChanged(object? sender, StructureChangedEventArgs e)
    {
        bool lost = e.ColumnSchemaChanged && _history.ColumnsChanged();
        if (lost) _looseRow = -1;
        OnStructureChanged(new(e.ColumnsChanged, e.FirstChangedRow, e.ColumnSchemaChanged));
        if (lost) HistoryLost?.Invoke();
    }

    // ── cells and columns ───────────────────────────────────────────────

    public override int ColumnCount => _model.ColumnCount;
    public override int RowCount => _model.RowCount;
    public override string Header(int column) => _model.Columns[column].Header;
    public override string GetText(int row, int column) => _model.GetDisplay(row, column);
    public override string GetEditText(int row, int column) => _model.GetEffectiveSource(row, column);
    public override string GetCopyText(int row, int column) => _model.CopiedText(row, column);
    public override string GetCopySource(int row, int column) => _model.CopiedSource(row, column);

    public override int GetColumnWidth(int column) => _model.GetColumnWidth(column);
    public override void SetColumnWidth(int column, int characters) => _model.SetColumnWidth(column, characters);
    public override void FitColumn(int column) => _model.FitColumn(column);
    public override int GetRowHeight(int row) => _model.GetRowHeight(row);
    public override void SetRowHeight(int row, int lines) => _model.SetRowHeight(row, lines);
    public override int GetRowLines(int row) => _model.GetRowLines(row);

    // ── sorting and filtering ───────────────────────────────────────────

    public override int ShownCount => _model.View.Count;
    public override int RowShownAt(int position) => _model.View.ModelRow(position);
    public override int PositionOf(int row) => _model.View.ViewRow(row);
    public override bool IsViewActive => _model.View.IsActive;
    public override bool IsSorted => _model.View.IsSorted;
    public override void Reveal(int row) => _model.View.Reveal(row);

    public override string ViewMark(int column) =>
        string.Concat(_model.View.Sorts.Where(s => s.Column == column).Select(s => s.Descending ? "\u25BC " : "\u25B2 ")) +
        (_model.View.IsColumnFiltered(column) ? "\u25BD " : string.Empty);

    // ── looks ───────────────────────────────────────────────────────────

    public override GridCellKind GetKind(int row, int column)
    {
        if (_model.IsBacklinks(column)) return GridCellKind.Link;
        if (_model.IsLink(column) && _model.GetCellError(row, column) == null)
            return _model.DescribeLink(row, column).State == LinkState.Broken ? GridCellKind.BrokenLink : GridCellKind.Link;
        if (!_model.IsFormula(row, column)) return GridCellKind.Text;
        if (_model.IsWaiting(row, column)) return GridCellKind.Waiting;
        return _model.GetCellError(row, column) != null ? GridCellKind.Error : GridCellKind.Formula;
    }

    public override bool ShowsNumber(int row, int column) => _model.ShowsNumber(row, column);
    public override bool IsTitleColumn(int column) => column == _model.NameColumn;
    public override bool IsOverride(int row, int column) => _model.IsException(row, column);
    public override bool HasFormulaMark(int column) => _model.GetFormulaCount(column) > 0 || _model.Columns[column].Formula != null;
    public override string HeaderPrefix(int column) => _model.IsBacklinks(column) ? "\u2190 " : string.Empty;
    public override bool Matches(int row, int column, string text) => Finder.Matches(_model, row, column, text);
    public override IReadOnlySet<int> FlaggedRows() => _model.GetValidationReport().FailingRows;

    public override IEnumerable<GridPlace> SourcesOf(int row, int column) =>
        _model.SourcesOf(row, column).Select(s => new GridPlace(s.Row, s.Column));

    public override IReadOnlyList<GridChip>? GetChips(int row, int column) =>
        _model.IsChips(column) ? _model.LinkItems(row, column).Select(ChipOf).ToList() : null;

    public static GridChip ChipOf(LinkItem item) => new(item.Text, item.Problem != null, item.Table?.TableName, item.Row);
}
