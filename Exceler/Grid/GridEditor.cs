using System.ComponentModel;

namespace Exceler;

// ════════════════════════════════════════════════════════════════════════
//  CONTROL  -  everything is drawn and handled by hand: painting, scrolling,
//  hit-testing, caret, selection, keyboard, mouse, clipboard, undo, filling,
//  and row / column resizing.
//
//  Layout (client coordinates):
//
//        ┌────────┬──────────────────────────────┬──┐
//        │ corner │ column headers  (frozen row) │  │
//        ├────────┼──────────────────────────────┤V │
//        │ row    │ data area                    │  │
//        │ numbers│ (scrolls both ways)          │  │
//        │(frozen)│                              │  │
//        ├────────┼──────────────────────────────┼──┤
//        │        │ horizontal scroll bar        │  │
//        └────────┴──────────────────────────────┴──┘
//
//  Rows have individual heights. A row with no fixed height grows to fit
//  its tallest cell; dragging a row border fixes the height.
// ════════════════════════════════════════════════════════════════════════

public sealed partial class GridEditor : Control
{
    // ── look & feel ─────────────────────────────────────────────────────
    private const int CellPad = 6;      // left/right padding inside a cell
    private const int FormulaMarkWidth = 14;    // room kept at the right of a header for the f that marks a column of formulas
    private const int FormulaMarkMinWidth = 70; // narrower columns keep all their room for the name
    private const int TopPad = 4;       // space above the first line of text
    private const int BorderGrab = 3;   // how close (px) the mouse must be to a header border to grab it
    private const int FillHandleSize = 7;       // the square at the current cell's corner that is dragged to fill
    private const int FillHandleGrab = 2;       // extra pixels around it that still count
    private const int WM_MOUSEHWHEEL = 0x020E;

    private static readonly Color GridLineColor = Theme.Border;
    private static readonly Color HeaderBackColor = Theme.ChromeBack;
    private static readonly Color HeaderActiveColor = Color.FromArgb(214, 228, 247);
    private static readonly Color HeaderTextColor = Theme.MutedText;
    private static readonly Color AccentColor = Theme.Accent;
    internal static readonly Color SelectionColor = Color.FromArgb(173, 214, 255);
    private static readonly Color BlockTint = Color.FromArgb(36, Theme.Accent); // over selected cells, whatever their own colour

    private const TextFormatFlags BaseText =
        TextFormatFlags.Left | TextFormatFlags.SingleLine |
        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    private const TextFormatFlags TopClipped = BaseText | TextFormatFlags.Top;
    private const TextFormatFlags TopEllipsis = TopClipped | TextFormatFlags.EndEllipsis;
    private const TextFormatFlags MiddleClipped = BaseText | TextFormatFlags.VerticalCenter;
    private const TextFormatFlags MiddleEllipsis = MiddleClipped | TextFormatFlags.EndEllipsis;

    private const TextFormatFlags RowNumberText =
        TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.SingleLine |
        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    private enum ResizeKind { None, Column, Row }

    // ── parts ───────────────────────────────────────────────────────────
    private GridModel _model = new();
    private readonly VScrollBar _vBar = new() { TabStop = false, Visible = false };
    private readonly HScrollBar _hBar = new() { TabStop = false, Visible = false };
    private readonly System.Windows.Forms.Timer _blink = new();

    // hover tips: a pause over a formula cell (or a column of formulas) explains it
    private readonly ToolTip _hoverTip = new() { ShowAlways = true };
    private readonly System.Windows.Forms.Timer _hoverTimer = new() { Interval = 450 };
    private int _hoverRow = -1, _hoverCol = -1; // what a tip would be about; column -1 = nothing, row -1 = a column header
    private Point _hoverPoint;
    private bool _hoverShown;
    private Font? _headerFont;

    // ── metrics (pixels) ────────────────────────────────────────────────
    private int _charW = 8;       // width of one character (monospace)
    private int _lineH = 16;      // height of one line of text
    private int _rowH = 24;       // height of a one-line row
    private int _headerH = 24;    // height of the column-header strip
    private int _rowHeaderW = 40; // width of the row-number strip
    private int _contentW, _contentH; // total size of the table
    private int _viewW, _viewH;       // size of the visible data area
    private bool _showV, _showH;      // which scroll bars are needed
    private int[] _colLeft = new int[1]; // x of each column's left edge (+ total width at the end)
    private int[] _rowTop = new int[1];  // y of each row's top edge (+ total height at the end)
    private int _rowCount;               // rows known to the current layout

    // ── current cell and in-cell editing state ──────────────────────────
    private int _curRow, _curCol;
    private bool _editing;
    private string _text = string.Empty; // the text being edited ('\n' separates lines)
    private int _caret, _anchor;         // selection = [min, max) of the two
    private int _editScroll;             // first visible character column while editing
    private int _editTopLine;            // first visible line while editing (fixed-height rows)
    private int _desiredCol;             // remembered column for Up/Down through short lines
    private int _editLines = 1;          // line count of the text being edited
    private int _editOtherLines = 1;     // tallest line count among the row's other cells
    private bool _caretVisible = true;
    private bool _dragSelecting;

    // ── filling: the selection is the source, dragged up or down its columns ──
    private bool _filling;
    private int _fillRow;          // the far end of the range being dragged over
    private Point _fillPoint;      // where the pointer is, for scrolling while it is outside the data area
    private readonly System.Windows.Forms.Timer _dragScroll = new() { Interval = 50 }; // while filling or selecting

    // ── picking a cell for the formula being typed ──────────────────────
    private readonly record struct PickedCell(int Start, int End, int Row, int Col); // the text it wrote; Row is -1 for a column
    private PickedCell? _picked;   // the last one, which another pick replaces; null once anything else happens
    private bool _picking;         // the text is being changed by a pick
    private bool _arrowsPick;      // arrow keys pick cells rather than move the caret, as when a cell is typed over

    // ── a click on a column header, which counts once the button is let go ──
    private int _headerPressed = -1;
    private Point _headerPoint;
    private bool _altUsed;         // Alt is down, and was for a key that the grid has handled
    private bool _headerClicked;   // the last press ended in such a click, which a second one makes a double-click

    // ── header-border resizing ──────────────────────────────────────────
    private ResizeKind _resizeKind = ResizeKind.None;
    private int _resizeIndex, _resizeStartPos, _resizeStartSize;

    // A row whose cells have changed, which goes to its place in the table's order when the user leaves it; -1 = none.
    // Doing it any sooner would pull the row away while it is being filled in.
    private int _looseRow = -1;
    private bool _clickMovedRows; // the last click did so, and the cell clicked on is no longer under the pointer

    public event EventHandler? CurrentCellChanged;
    public event EventHandler? EditingChanged;

    /// <summary>The text or caret of the cell being edited changed (raised on every keystroke and caret move while editing).</summary>
    public event EventHandler? EditTextChanged;
    public event EventHandler<ColumnContextMenuEventArgs>? ColumnContextMenuRequested;

    /// <summary>A column's header was clicked; the flag says that Shift was down.</summary>
    public event Action<int, bool>? HeaderClicked;

    /// <summary>The click just reported was the first half of a double-click, which means something else.</summary>
    public event Action? HeaderClickTakenBack;

    /// <summary>Undo was asked for when there is no cell edit left to undo.</summary>
    public event EventHandler? NothingToUndo;

    /// <summary>Redo was asked for when there is no cell edit left to redo.</summary>
    public event EventHandler? NothingToRedo;

    /// <summary>A cell edit was recorded, after which nothing undone before can be redone.</summary>
    internal event Action? Recorded;

    /// <summary>The columns changed in a way that the cell edits can't be taken back across, so they were forgotten.</summary>
    internal event Action? HistoryLost;

    /// <summary>Shows another table, because an edit there is to be undone or redone. False if it can't be shown.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<GridModel, bool>? ShowTable { get; set; }

    /// <summary>Something the user should be told about what was just done.</summary>
    public event Action<string>? Notice;

    /// <summary>
    /// Runs a change that the cell undo stack can't take back (a paste that adds columns), letting the owner keep a copy
    /// of the workbook to return to.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Action<string, Action>? RunReversibly { get; set; }

    /// <summary>A row was inserted or deleted, directly or by undo / redo. (Cell changes are reported by the model.)</summary>
    public event EventHandler? RowsChanged;

    /// <summary>Shift+F2: the user wants to edit the current row as text.</summary>
    public event EventHandler? EditRowRequested;

    /// <summary>Asks for the current cell, or the edit in progress, to be shown in a window of its own.</summary>
    internal event Action? EditInWindowRequested;

    public GridEditor()
    {
        SetStyle(ControlStyles.UserPaint
               | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw
               | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Color.White;
        ForeColor = Theme.Text;

        _vBar.ValueChanged += (_, _) => Invalidate();
        _hBar.ValueChanged += (_, _) =>
        {
            Invalidate();
            PlaceRenameBox(_renaming);
        };
        Controls.Add(_vBar);
        Controls.Add(_hBar);

        _blink.Interval = SystemInformation.CaretBlinkTime > 0 ? SystemInformation.CaretBlinkTime : 530;
        _blink.Tick += OnBlinkTick;
        _hoverTimer.Tick += OnHoverTick;
        _dragScroll.Tick += OnDragScrollTick;

        _model.StructureChanged += Model_StructureChanged;
        _model.CellChanged += Model_CellChanged;

        // The editing maths assume a monospace font: caret x = column * _charW.
        Font = Theme.CreateMonoFont();
        UpdateFontMetrics();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _blink.Dispose();
            _hoverTimer.Dispose();
            _dragScroll.Dispose();
            _hoverTip.Dispose();
            _headerFont?.Dispose();
        }
        base.Dispose(disposing);
    }

    // ════════════════════════════════════════════════════════════════════
    //  Public API
    // ════════════════════════════════════════════════════════════════════

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public GridModel Model
    {
        get => _model;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(value, _model)) return;

            CancelEdit();
            CancelFill();
            EndBlockDrag();
            SettleRow();
            _hasBlock = false;
            _model.StructureChanged -= Model_StructureChanged;
            _model.CellChanged -= Model_CellChanged;

            _model = value;
            _columnsKnown = _model.ColumnCount;
            _model.StructureChanged += Model_StructureChanged;
            _model.CellChanged += Model_CellChanged;

            _curCol = 0;
            _curRow = _model.View.IsActive ? _model.View.ModelRow(0) : 0;
            _vBar.Value = 0;
            _hBar.Value = 0;

            RecalcAll();
            Invalidate();
            CurrentCellChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [Browsable(false)] public int CurrentRow => _curRow;
    [Browsable(false)] public int CurrentColumn => _curCol;
    [Browsable(false)] public bool IsEditing => _editing;

    /// <summary>The text being edited; meaningful while <see cref="IsEditing"/>.</summary>
    [Browsable(false)] public string EditText => _text;

    /// <summary>The caret position in <see cref="EditText"/>.</summary>
    [Browsable(false)] public int EditCaret => _caret;

    /// <summary>What the cell just picked means in the formula, or why it can't be used; null at any other time.</summary>
    [Browsable(false)] public string? PickNote { get; private set; }

    /// <summary>True when a click on a cell would put its name into the formula being typed.</summary>
    [Browsable(false)] public bool CanPick => PickPlace(out _, out _) != null;

    private string _highlighted = string.Empty;

    /// <summary>Text that Find is looking for: cells that show it are marked. Blank for none.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Highlighted
    {
        get => _highlighted;
        set
        {
            if (_highlighted == value) return;
            _highlighted = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Makes a cell current (committing any edit in progress) and scrolls it into view. A changed row that this leaves goes
    /// to its place in the table's order. Nothing else stays selected.
    /// </summary>
    public void SelectCell(int row, int col) => MoveTo(row, col);

    private void MoveTo(int row, int col, bool keepBlock = false, bool sideways = true)
    {
        CommitEdit();
        if (_model.RowCount == 0 || _model.ColumnCount == 0) return;

        row = Math.Clamp(row, 0, _model.RowCount - 1);
        col = Math.Clamp(col, 0, _model.ColumnCount - 1);
        var moved = row != _looseRow ? SettleRow() : null;
        if (moved is { } move) row = PlaceAfter(row, move.From, move.To);
        bool changed = row != _curRow || col != _curCol || moved != null;
        _curRow = row;
        _curCol = col;
        Reveal(row);
        bool let = _hasBlock && !(keepBlock && InBlock(PositionOf(row), col));
        if (let) _hasBlock = false;

        EnsureCellVisible(row, col, sideways);
        Invalidate();
        if (changed) CurrentCellChanged?.Invoke(this, EventArgs.Empty);
        else if (let) SelectionChanged?.Invoke(this, EventArgs.Empty);
        if (moved is { } to && !_model.View.IsSorted) // last, so that nothing overwrites it
            Notice?.Invoke($"The row went to its place by {_model.RowOrder!.Describe()}: it is now row {to.To + 1:N0}. Ctrl+Z puts it back.");
    }

    /// <summary>True while a changed row may still be out of its place, because the user is on it.</summary>
    internal bool HasLooseRow => _looseRow >= 0;

    /// <summary>
    /// Puts the row that was being changed in its place in the table's order. Undo takes it back together with the change
    /// that moved it. Returns where it went, or null if it is there already.
    /// </summary>
    internal (int From, int To)? SettleRow()
    {
        int from = _looseRow;
        _looseRow = -1;
        if (from < 0 || from >= _model.RowCount) return null;

        int to = _model.PlaceOf(from);
        if (to == from) return null;
        _model.MoveRow(from, to);
        Record(new Step(to, _curCol, Array.Empty<CellEdit>(), null, Moved: (from, to), Chained: true));
        _curRow = PlaceAfter(_curRow, from, to);
        return (from, to);
    }

    /// <summary>The number a row has after another has moved.</summary>
    private static int PlaceAfter(int row, int from, int to)
    {
        if (row == from) return to;
        if (row > from) row--;
        return row >= to ? row + 1 : row;
    }

    /// <summary>
    /// Puts every row in its place in the table's order, numbering those that need it, as one undoable step. Returns true if
    /// anything changed.
    /// </summary>
    internal bool ArrangeRows(bool withLastStep = false)
    {
        CommitEdit();
        _looseRow = -1;
        if (_model.RowOrder is not { } order) return false;

        var numbered = _model.NumberNewRows();
        var rows = _model.Arrangement(order);
        if (rows == null && numbered.Count == 0) return false;
        if (rows != null)
        {
            _hasBlock = false; // its rows may be anywhere now
            _model.Reorder(rows);
            if (_curRow < rows.Length) _curRow = Array.IndexOf(rows, _curRow);
        }
        Record(new Step(_curRow, _curCol, Array.Empty<CellEdit>(), null,
            Pasted: numbered.Count > 0 ? numbered.ToArray() : null, Arranged: rows, Chained: withLastStep));
        if (_model.RowCount > 0 && _model.ColumnCount > 0) EnsureCellVisible(_curRow, _curCol);
        CurrentCellChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Selects a column (and ensures it is visible horizontally), even if the table has 0 rows. With
    /// <paramref name="toRow"/>, the current row is scrolled into view as well.
    /// </summary>
    public void SelectColumn(int col, bool toRow = true)
    {
        CommitEdit();
        if (_model.ColumnCount == 0) return;

        col = Math.Clamp(col, 0, _model.ColumnCount - 1);
        int row = _model.RowCount > 0 ? Math.Clamp(_curRow, 0, _model.RowCount - 1) : 0;
        bool changed = row != _curRow || col != _curCol || _hasBlock;
        _curRow = row;
        _curCol = col;
        _hasBlock = false;

        if (_model.RowCount > 0 && toRow)
        {
            EnsureCellVisible(row, col);
        }
        else if (_viewW > 0 && col + 1 < _colLeft.Length)
        {
            int left = _colLeft[col], right = _colLeft[col + 1];
            int sx = ScrollX;
            if (right > sx + _viewW) sx = right - _viewW;
            if (left < sx) sx = left;
            SetScroll(_hBar, _showH, sx);
        }

        Invalidate();
        if (changed) CurrentCellChanged?.Invoke(this, EventArgs.Empty);
    }

    public void BeginEdit() => BeginEdit(replace: false);

    /// <summary>Does what pressing the key in the grid would do (for menu commands), whether or not a cell is being edited.</summary>
    public void PerformKey(Keys keys) => OnKeyDown(new KeyEventArgs(keys));

    /// <summary>
    /// Sorts or filters what is shown. The current cell goes along with its row if that is still there, or, with
    /// <paramref name="stay"/>, remains where it is on the screen, so that nothing scrolls.
    /// </summary>
    public void ChangeView(Action<RowView> change, bool stay = false)
    {
        CommitEdit();
        CancelFill();
        SettleRow();
        _hasBlock = false; // its rows won't be next to each other
        int position = PositionOf(_curRow);
        change(_model.View);
        if (stay && position >= 0 && _model.View.Count > 0) _curRow = RowShownAt(Math.Min(position, _model.View.Count - 1));
        else KeepCurrentRowShown();
        RecalcRows(0);
        UpdateScrollBars();
        if (!stay) EnsureCellVisible(_curRow, _curCol);
        Invalidate();
        CurrentCellChanged?.Invoke(this, EventArgs.Empty);
    }

    // Positions on screen and rows of the table differ while the table is sorted or filtered.
    private int PositionOf(int row) => _model.View.ViewRow(row);
    private int RowShownAt(int position) => _model.View.ModelRow(position);

    /// <summary>The row a number of places above or below the current one, as shown.</summary>
    private int RowFromCurrent(int places) =>
        _model.View.Count == 0 ? 0 : RowShownAt(Math.Clamp(PositionOf(_curRow) + places, 0, _model.View.Count - 1));

    /// <summary>Puts a row just added to a sorted or filtered table where it should show.</summary>
    private void PlaceRow(int row, int position)
    {
        if (!_model.View.IsActive) return;
        _model.View.Place(row, position);
        RecalcRows(0);
        UpdateScrollBars();
    }

    private void Reveal(int row)
    {
        if (PositionOf(row) >= 0) return;
        _model.View.Reveal(row);
        RecalcRows(0);
        UpdateScrollBars();
    }

    private void KeepCurrentRowShown()
    {
        if (_model.RowCount > 0 && PositionOf(_curRow) < 0) _curRow = RowShownAt(0);
    }

    public void CommitEdit()
    {
        CommitRename();
        if (!_editing) return;
        ApplyEdit(_curRow, _curCol, _text);
        SetEditing(false);
        Invalidate();
    }

    public void CancelEdit()
    {
        CancelRename();
        if (!_editing) return;
        SetEditing(false);
        Invalidate();
    }

    /// <summary>
    /// Deletes the selected rows, as one undoable step. A table keeps one row, cleared, because the Text view and .xlrz
    /// files record columns through rows.
    /// </summary>
    public void DeleteRows()
    {
        CommitEdit();
        if (_model.RowCount == 0 || _model.ColumnCount == 0) return;

        var block = Selected;
        int position = block.Top, first = RowShownAt(position);
        var rows = RowsAt(block.Top, block.Bottom);
        int linked = _model.CountLinksTo(rows);
        string these = rows.Length == 1 ? "this row" : "these rows";
        if (linked > 0 && MessageBox.Show(this,
                (linked == 1 ? $"1 cell links to {these} and will be broken." : $"{linked:N0} cells link to {these} and will be broken.") +
                $"\n\nDelete {(rows.Length == 1 ? "it" : "them")} anyway?",
                rows.Length == 1 ? "Delete row" : $"Delete {rows.Length:N0} rows",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        bool all = rows.Length == _model.RowCount, cleared = false;
        if (all)
        {
            cleared = SetRow(first, Enumerable.Repeat(string.Empty, _model.ColumnCount).ToArray());
            rows = rows[1..];
            if (rows.Length == 0) return;
        }
        Record(new Step(all ? rows[0] : first, _curCol, Array.Empty<CellEdit>(), null, _model.RemoveRows(rows), Chained: cleared));
        _looseRow = -1;

        RowsChanged?.Invoke(this, EventArgs.Empty);
        SelectCell(RowShownAt(Math.Min(position, _model.View.Count - 1)), _curCol);
        CurrentCellChanged?.Invoke(this, EventArgs.Empty); // the same position now holds another row
    }

    /// <summary>
    /// Inserts a row before <paramref name="index"/> and selects it, as one undoable step. Without
    /// <paramref name="values"/> it gets the formulas of the calculated columns, taken from the current row.
    /// </summary>
    public void InsertRow(int index, string[]? values = null, int? column = null)
    {
        CommitEdit();
        if (_model.ColumnCount == 0) return;
        if (_looseRow >= 0) // above or below this row means where it belongs
        {
            int offset = index - _curRow;
            SettleRow();
            if (offset is 0 or 1) index = _curRow + offset;
        }

        index = Math.Clamp(index, 0, _model.RowCount);
        int col = column ?? _curCol;
        values ??= _model.NewRowValues(_model.RowCount > 0 ? _curRow : -1);
        // Where it shows: above the current row, or below it, or at the end.
        int position = index >= _model.RowCount && index != _curRow + 1 ? _model.View.Count
            : index == _curRow ? PositionOf(_curRow)
            : PositionOf(_curRow) + 1;
        _model.InsertRow(index, values);
        PlaceRow(index, position);
        if (!_model.IsBlankRow(index)) _model.ApplyDefaults(index);
        var inserted = Enumerable.Range(0, _model.ColumnCount).Select(c => _model.GetSource(index, c)).ToArray();
        Record(new Step(index, col, Array.Empty<CellEdit>(), inserted, Position: position));

        RowsChanged?.Invoke(this, EventArgs.Empty);
        SelectCell(index, col);
        if (!_model.IsBlankRow(index)) _looseRow = index;
        CurrentCellChanged?.Invoke(this, EventArgs.Empty); // the same position now holds another row
    }

    /// <summary>Replaces the sources of a whole row, as one undoable step.</summary>
    /// <returns>True if that changed anything.</returns>
    public bool SetRow(int row, IReadOnlyList<string> values)
    {
        CommitEdit();
        if (row < 0 || row >= _model.RowCount) return false;

        var changes = new List<CellEdit>();
        for (int c = 0; c < _model.ColumnCount && c < values.Count; c++)
        {
            string old = _model.GetSource(row, c);
            string text = Sanitize(values[c]);
            if (old != text) changes.Add(new CellEdit(c, old, text));
        }
        if (changes.Count == 0) return false;

        bool unused = _model.IsBlankRow(row);
        foreach (var cell in changes)
            _model.SetCell(row, cell.Col, cell.New);
        if (unused && !_model.IsBlankRow(row))
            changes.AddRange(_model.ApplyDefaults(row).Select(d => new CellEdit(d.Column, string.Empty, d.Value)));
        Record(new Step(row, _curCol, changes.ToArray(), null));
        _looseRow = row;
        return true;
    }

    /// <summary>Inserts a row above the selected ones, or below them.</summary>
    public void InsertRowBeside(bool above)
    {
        CommitEdit();
        if (_hasBlock) SelectCell(RowShownAt(above ? Selected.Top : Selected.Bottom), _curCol);
        InsertRow(_model.RowCount == 0 || above ? _curRow : _curRow + 1);
    }

    /// <summary>Sizes a column to its widest line of text (header included), up to 255 characters.</summary>
    public void AutoFitColumn(int column)
    {
        if (column < 0 || column >= _model.ColumnCount) return;

        int chars = TextLines.LongestLine(_model.Columns[column].Header);
        for (int r = 0; r < _model.RowCount; r++)
            chars = Math.Max(chars, TextLines.LongestLine(_model.GetDisplay(r, column)) +
                                    (_model.IsChips(column) ? 2 * _model.LinkItems(r, column).Count : 0));
        chars = Math.Min(chars, 255);

        _model.SetColumnWidth(column, chars * _charW + 2 * CellPad + 1);
    }

    /// <summary>Clears a row's fixed height so it fits its text again.</summary>
    public void AutoFitRow(int row)
    {
        if (row < 0 || row >= _model.RowCount) return;
        _model.SetRowHeight(row, 0);
    }

    // ════════════════════════════════════════════════════════════════════
    //  Model notifications
    // ════════════════════════════════════════════════════════════════════

    private void Model_StructureChanged(object? sender, StructureChangedEventArgs e)
    {
        if (e.ColumnSchemaChanged)
        {
            CancelEdit();
            CancelFill();
            if (!OnlyIdAdded()) // which no cell edit minds
            {
                ClearUndo();
                HistoryLost?.Invoke();
            }
        }

        // A block is made of places on the screen, so it holds as long as there are as many.
        bool let = _hasBlock && (e.ColumnSchemaChanged || _rowCount != _model.View.Count);
        if (let) _hasBlock = false;
        if (e.ColumnsChanged) RecalcColumns();
        // Sorted or filtered, a table row says nothing about which positions moved.
        if (e.FirstChangedRow != int.MaxValue || _rowCount != _model.View.Count)
            RecalcRows(_model.View.IsActive ? 0 : Math.Min(e.FirstChangedRow, _rowCount));

        int prevRow = _curRow, prevCol = _curCol;
        if (_model.ColumnCount == 0)
        {
            _curRow = 0;
            _curCol = 0;
        }
        else
        {
            _curRow = _model.RowCount > 0 ? Math.Clamp(_curRow, 0, _model.RowCount - 1) : 0;
            _curCol = Math.Clamp(_curCol, 0, _model.ColumnCount - 1);
            KeepCurrentRowShown();
        }

        UpdateScrollBars();
        if (_editing) EnsureCaretVisible();
        Invalidate();

        if (prevRow != _curRow || prevCol != _curCol || e.ColumnsChanged || let)
            CurrentCellChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Model_CellChanged(object? sender, CellChangedEventArgs e)
    {
        RefreshRowHeight(e.Row); // the text may have gained or lost lines
        Invalidate();
    }
}
