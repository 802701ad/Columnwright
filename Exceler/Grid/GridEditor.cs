using System.ComponentModel;
using System.Runtime.InteropServices;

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

    // ── undo / redo (cells and rows, of any table) ──────────────────────
    private readonly record struct CellEdit(int Col, string Old, string New);

    // One undoable step. Either a change to a block of cells (Pasted != null), rows that were deleted, or a step on one
    // row: some of its cells changed, or (Inserted != null) the whole row was inserted.
    private readonly record struct RemoteEdit(GridModel Table, int Row, int Col, string Old, string New);

    private sealed record Step(int Row, int Col, CellEdit[] Cells, string[]? Inserted, DeletedRow[]? Deleted = null,
        RemoteEdit[]? Remote = null, CellChange[]? Pasted = null, int Appended = 0,
        int Position = 0,  // where an inserted row showed, to put it back there
        (int Row, int Col, int Rows)? Area = null, // the last cell of the block changed, which begins at Row and Col
        (int From, int To)? Moved = null, int[]? Arranged = null, // rows put in the table's order, after everything else in the step
        bool Chained = false,  // a consequence of the step before, taken back along with it
        GridModel? AppendedTo = null) // the table that a row was added to, for the cells in Remote
    {
        /// <summary>The table the step was taken in. Set as it is recorded.</summary>
        public GridModel? Table { get; init; }
    }

    private readonly Stack<Step> _undo = new();
    private readonly Stack<Step> _redo = new();
    private int _columnsKnown; // how many columns the table had when last looked at

    /// <summary>The cell edits that could be undone and redone at some moment, the latest first.</summary>
    internal sealed class History
    {
        private readonly Step[] _undo, _redo;

        internal History(GridEditor grid, Func<GridModel, GridModel>? tables)
        {
            Step Moved(Step step) => tables == null ? step : step with
            {
                Table = tables(step.Table!),
                AppendedTo = step.AppendedTo is { } to ? tables(to) : null,
                Remote = step.Remote?.Select(e => e with { Table = tables(e.Table) }).ToArray(),
                Pasted = step.Pasted?.Select(c => c with { Table = tables(c.Table) }).ToArray()
            };
            _undo = grid._undo.Select(Moved).ToArray();
            _redo = grid._redo.Select(Moved).ToArray();
        }

        internal void PutInto(GridEditor grid)
        {
            grid.ClearUndo();
            foreach (var step in _undo.Reverse()) grid._undo.Push(step);
            foreach (var step in _redo.Reverse()) grid._redo.Push(step);
        }
    }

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

    public void Undo()
    {
        if (_editing) return;
        if (_undo.Count == 0)
        {
            NothingToUndo?.Invoke(this, EventArgs.Empty);
            return;
        }
        _looseRow = -1; // it goes back to where it was, not on to its place
        Step step;
        bool moved = false;
        do
        {
            if (!GoTo(_undo.Peek())) return;
            step = _undo.Pop();
            _redo.Push(step);
            TakeBack(step);
            moved |= step.Deleted != null || step.Moved != null || step.Arranged != null;
        } while (step.Chained && _undo.Count > 0);
        SelectCell(step.Row, step.Col);
        SelectArea(step);
        if (moved) CurrentCellChanged?.Invoke(this, EventArgs.Empty);
    }

    [Browsable(false)] internal bool CanUndo => _undo.Count > 0;
    [Browsable(false)] internal bool CanRedo => _redo.Count > 0;

    private void Record(Step step)
    {
        _undo.Push(step with { Table = _model });
        _redo.Clear();
        Recorded?.Invoke();
    }

    /// <summary>Shows the table that a step was taken in.</summary>
    private bool GoTo(Step step)
    {
        if (ReferenceEquals(step.Table, _model)) return true;
        return step.Table is { } table && ShowTable?.Invoke(table) == true && ReferenceEquals(table, _model);
    }

    /// <summary>Hands over the cell edits, leaving none, with the tables they are about replaced by others.</summary>
    internal History TakeHistory(Func<GridModel, GridModel>? tables = null)
    {
        var history = new History(this, tables);
        ClearUndo();
        return history;
    }

    /// <summary>Forgets what was undone, because something else is about to be done instead.</summary>
    internal void ForgetRedo() => _redo.Clear();

    /// <summary>True if all that happened to the columns is that Exceler put its ID column after them.</summary>
    private bool OnlyIdAdded()
    {
        int before = _columnsKnown;
        _columnsKnown = _model.ColumnCount;
        return _columnsKnown == before + 1 && RowIds.IsIdColumn(_model.Columns[before].Header);
    }

    private void TakeBack(Step step)
    {
        if (step.Moved is { } move) _model.MoveRow(move.To, move.From);
        if (step.Arranged != null) _model.Reorder(GridModel.Inverse(step.Arranged));
        if (step.Pasted != null)
        {
            _model.BeginUpdate();
            GridModel.Replay(step.Pasted, undo: true);
            for (int i = 0; i < step.Appended; i++)
                _model.RemoveRow(_model.RowCount - 1);
            _model.EndUpdate();
            if (step.Appended > 0) RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        if (step.Inserted != null)
        {
            _model.RemoveRow(step.Row);
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        if (step.Deleted != null)
        {
            _model.RestoreRows(step.Deleted);
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        foreach (var cell in step.Cells)
            _model.SetCell(step.Row, cell.Col, cell.Old);
        foreach (var edit in (step.Remote ?? Array.Empty<RemoteEdit>()).Reverse())
            edit.Table.SetCell(edit.Row, edit.Col, edit.Old);
        step.AppendedTo?.RemoveRow(step.AppendedTo.RowCount - 1);
    }

    public void Redo()
    {
        if (_editing) return;
        if (_redo.Count == 0)
        {
            NothingToRedo?.Invoke(this, EventArgs.Empty);
            return;
        }
        _looseRow = -1;
        Step step;
        bool moved = false;
        do
        {
            if (!GoTo(_redo.Peek())) return;
            step = _redo.Pop();
            _undo.Push(step);
            DoAgain(step);
            moved |= step.Deleted != null || step.Moved != null || step.Arranged != null;
        } while (_redo.Count > 0 && _redo.Peek().Chained);
        SelectCell(step.Row, step.Col);
        SelectArea(step);
        if (moved) CurrentCellChanged?.Invoke(this, EventArgs.Empty);
    }

    private void DoAgain(Step step)
    {
        if (step.Pasted != null)
        {
            _model.BeginUpdate();
            for (int i = 0; i < step.Appended; i++)
                _model.AddRow();
            GridModel.Replay(step.Pasted, undo: false);
            _model.EndUpdate();
            if (step.Appended > 0) RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        if (step.Inserted != null)
        {
            _model.InsertRow(step.Row, step.Inserted);
            PlaceRow(step.Row, step.Position);
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        if (step.Deleted != null)
        {
            _model.RemoveRows(step.Deleted.Select(d => d.Row).ToArray());
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        foreach (var cell in step.Cells)
            _model.SetCell(step.Row, cell.Col, cell.New);
        step.AppendedTo?.AddRow();
        foreach (var edit in step.Remote ?? Array.Empty<RemoteEdit>())
            edit.Table.SetCell(edit.Row, edit.Col, edit.New);
        if (step.Moved is { } move) _model.MoveRow(move.From, move.To);
        if (step.Arranged != null) _model.Reorder(step.Arranged);
    }

    /// <summary>
    /// Pastes a block of cells, its first cell on the first one selected, adding the rows it needs. A block that is wider
    /// than the table adds columns too.
    /// </summary>
    internal void PasteBlock(IReadOnlyList<string[]> block)
    {
        CommitEdit();
        if (_model.ColumnCount == 0 || block.Count == 0) return;
        if (!_hasBlock) SettleRow(); // the rows of a block stay as they are seen until it has been pasted into
        block = FitSelection(block);

        int row = _model.RowCount == 0 ? 0 : RowShownAt(Selected.Top), col = Selected.Left;
        int width = block.Max(r => r.Length);
        bool arranged = false;
        // Sorted or filtered, the block goes into the rows as they are shown, and any more at the end of the table.
        int[]? targets = null;
        if (_model.View.IsActive)
        {
            int top = PositionOf(row), shown = _model.View.Count;
            targets = Enumerable.Range(0, block.Count)
                .Select(i => top + i < shown ? RowShownAt(top + i) : _model.RowCount + top + i - shown)
                .ToArray();
        }
        int extra = col + width - _model.ColumnCount;
        PasteResult? result = null;
        if (extra > 0 && RunReversibly != null)
        {
            var model = _model;
            RunReversibly("Paste", () =>
            {
                model.BeginUpdate();
                for (int i = 1; i <= extra; i++)
                    model.AddColumn(model.UnusedName($"Column{model.ColumnCount + 1}"));
                result = model.PasteBlock(row, col, block, targets: targets);
                arranged = model.ArrangeRows();
                model.EndUpdate();
            });
        }
        else
        {
            extra = 0;
            result = _model.PasteBlock(row, col, block, targets: targets);
            if (result.Changes.Count > 0 || result.RowsAdded > 0)
            {
                Record(new Step(row, col, Array.Empty<CellEdit>(), null,
                    Pasted: result.Changes.ToArray(), Appended: result.RowsAdded, Area: PastedArea()));
                arranged = ArrangeRows(withLastStep: true);
                row = _curRow; // where the first row pasted went
            }
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        SelectCell(row, col);
        if (!arranged) SelectArea(new Step(row, col, Array.Empty<CellEdit>(), null, Area: PastedArea()));
        CurrentCellChanged?.Invoke(this, EventArgs.Empty);
        if (result != null) Report(result, extra, arranged); // last, so that nothing overwrites it

        (int, int, int)? PastedArea() => (targets?[^1] ?? row + block.Count - 1, Math.Min(col + width, _model.ColumnCount) - 1, block.Count);
    }

    /// <summary>Forgets the cell edits, after a change to the workbook that they can no longer be taken back across.</summary>
    internal void ClearUndo()
    {
        _undo.Clear();
        _redo.Clear();
        _looseRow = -1;
    }

    private void Report(PasteResult result, int columnsAdded, bool arranged)
    {
        string message = $"Pasted {result.Changes.Count:N0} cells";
        if (result.RowsAdded > 0) message += $", adding {result.RowsAdded:N0} rows";
        if (columnsAdded > 0) message += $" and {columnsAdded:N0} columns";
        if (arranged) message += $". The rows went to their places by {_model.RowOrder!.Describe()}";
        if (result.Skipped > 0) message += $". {result.Skipped:N0} were not pasted into ID or linked-row columns";
        Notice?.Invoke(message + ". Ctrl+Z undoes it.");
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

    // ════════════════════════════════════════════════════════════════════
    //  Layout and scrolling
    // ════════════════════════════════════════════════════════════════════

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateFontMetrics();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateScrollBars();
        Invalidate();
    }

    private void UpdateFontMetrics()
    {
        _headerFont?.Dispose();
        _headerFont = new Font(Font, FontStyle.Bold);

        // GDI advances are whole pixels for a fixed-pitch font, so measuring 10 glyphs is exact.
        const TextFormatFlags measure =
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        Size size = TextRenderer.MeasureText("MMMMMMMMMM", Font,
                        new Size(int.MaxValue, int.MaxValue), measure);

        _charW = Math.Max(1, size.Width / 10);
        _lineH = Math.Max(Font.Height, size.Height);
        _rowH = _lineH + 2 * TopPad;
        _headerH = _rowH;

        RecalcAll();
    }

    private void RecalcAll()
    {
        RecalcColumns();
        _rowCount = 0;
        RecalcRows(0);
        UpdateScrollBars();
    }

    private void RecalcColumns()
    {
        int n = _model.ColumnCount;
        if (_colLeft.Length != n + 1) _colLeft = new int[n + 1];

        int x = 0;
        for (int c = 0; c < n; c++)
        {
            _colLeft[c] = x;
            x += _model.Columns[c].Width;
        }
        _colLeft[n] = x;
        _contentW = x;
    }

    /// <summary>Recomputes row positions from <paramref name="fromRow"/> to the end.</summary>
    private void RecalcRows(int fromRow)
    {
        int n = _model.View.Count;
        if (_rowTop.Length < n + 1)
            Array.Resize(ref _rowTop, Math.Max(n + 1, _rowTop.Length * 2));

        for (int r = Math.Min(fromRow, _rowCount); r < n; r++)
            _rowTop[r + 1] = _rowTop[r] + RowHeightPx(RowShownAt(r));

        _rowCount = n;
        _contentH = _rowTop[n];
    }

    /// <summary>How far a row grows by itself, so that one long text doesn't push the rows around it out of sight.</summary>
    private const int MaxAutoLines = 12;

    /// <summary>Height in pixels a row should have right now.</summary>
    private int RowHeightPx(int row)
    {
        int fixedHeight = _model.GetRowHeight(row);
        if (fixedHeight > 0) return fixedHeight;

        int lines = _model.GetRowLines(row);
        if (_editing && row == _curRow)
            lines = Math.Max(_editOtherLines, _editLines); // grows and shrinks while typing

        return Math.Min(lines, MaxAutoLines) * _lineH + 2 * TopPad;
    }

    /// <summary>Re-lays out the rows from this one down if its height no longer matches.</summary>
    private void RefreshRowHeight(int row)
    {
        int position = PositionOf(row);
        if (position < 0 || position >= _rowCount) return;
        if (_rowTop[position + 1] - _rowTop[position] == RowHeightPx(row)) return;

        RecalcRows(position);
        UpdateScrollBars();
        Invalidate();
    }

    /// <summary>Decides which scroll bars are needed and sets their ranges and positions.</summary>
    private void UpdateScrollBars()
    {
        _rowHeaderW = Math.Max(2, _model.RowCount.ToString().Length) * _charW + 2 * CellPad;

        int barW = SystemInformation.VerticalScrollBarWidth;
        int barH = SystemInformation.HorizontalScrollBarHeight;
        int availW = ClientSize.Width - _rowHeaderW;
        int availH = ClientSize.Height - _headerH;

        // Each scroll bar eats space the other one may need, so iterate until stable.
        bool needV = false, needH = false;
        for (int pass = 0; pass < 2; pass++)
        {
            needV = _contentH > availH - (needH ? barH : 0);
            needH = _contentW > availW - (needV ? barW : 0);
        }
        _showV = needV;
        _showH = needH;
        _viewW = Math.Max(0, availW - (needV ? barW : 0));
        _viewH = Math.Max(0, availH - (needH ? barH : 0));

        ConfigureBar(_vBar, needV,
            new Rectangle(ClientSize.Width - barW, _headerH, barW, _viewH),
            _contentH, _viewH, _rowH);
        ConfigureBar(_hBar, needH,
            new Rectangle(_rowHeaderW, ClientSize.Height - barH, _viewW, barH),
            _contentW, _viewW, _charW * 4);
    }

    // For a WinForms ScrollBar the largest reachable Value is Maximum - LargeChange + 1,
    // so Maximum = content - 1 and LargeChange = viewport gives Value in [0, content - viewport].
    private static void ConfigureBar(ScrollBar bar, bool show, Rectangle bounds, int content, int view, int smallChange)
    {
        if (!show)
        {
            bar.Visible = false;
            bar.Value = 0;
            return;
        }

        bar.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        bar.Minimum = 0;
        bar.Maximum = Math.Max(0, content - 1);
        bar.LargeChange = Math.Max(1, view);
        bar.SmallChange = Math.Max(1, smallChange);
        bar.Visible = true;
        SetScroll(bar, true, bar.Value); // re-clamp
    }

    private static void SetScroll(ScrollBar bar, bool active, int value)
    {
        if (!active) return;
        int max = Math.Max(0, bar.Maximum - bar.LargeChange + 1);
        bar.Value = Math.Clamp(value, 0, max);
    }

    private int ScrollX => _showH ? _hBar.Value : 0;
    private int ScrollY => _showV ? _vBar.Value : 0;

    private void ScrollBy(int dx, int dy)
    {
        if (dx != 0) SetScroll(_hBar, _showH, _hBar.Value + dx);
        if (dy != 0) SetScroll(_vBar, _showV, _vBar.Value + dy);
    }

    private void EnsureCellVisible(int row, int col, bool sideways = true, bool upright = true)
    {
        int position = PositionOf(row);
        if (_viewW <= 0 || _viewH <= 0 || col + 1 >= _colLeft.Length || position < 0 || position >= _rowCount) return;

        int left = _colLeft[col], right = _colLeft[col + 1];
        int sx = ScrollX;
        if (right > sx + _viewW) sx = right - _viewW;
        if (left < sx) sx = left; // if the column is wider than the view, show its left edge
        if (sideways) SetScroll(_hBar, _showH, sx);
        if (!upright) return;

        int top = _rowTop[position], bottom = _rowTop[position + 1];
        int sy = ScrollY;
        if (bottom > sy + _viewH) sy = bottom - _viewH;
        if (top < sy) sy = top; // if the row is taller than the view, show its top edge
        SetScroll(_vBar, _showV, sy);
    }

    /// <summary>Index of the interval [edges[i], edges[i+1]) containing value, or -1.</summary>
    private static int FindEdge(int[] edges, int count, int value)
    {
        if (count <= 0 || value < 0 || value >= edges[count]) return -1;
        int lo = 0, hi = count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (edges[mid] <= value) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    private int ColumnAt(int x) => FindEdge(_colLeft, _colLeft.Length - 1, x);
    private int RowAt(int y) => FindEdge(_rowTop, _rowCount, y);

    private int HitTestColumnHeader(Point p)
    {
        if (p.Y < 0 || p.Y >= _headerH || p.X < _rowHeaderW || p.X >= _rowHeaderW + _viewW)
            return -1;
        return ColumnAt(p.X - _rowHeaderW + ScrollX);
    }

    /// <summary>The row whose number is at the point, or -1.</summary>
    private int HitTestRowHeader(Point p)
    {
        if (p.X < 0 || p.X >= _rowHeaderW || p.Y < _headerH || p.Y >= _headerH + _viewH)
            return -1;
        int position = RowAt(p.Y - _headerH + ScrollY);
        return position < 0 ? -1 : RowShownAt(position);
    }

    private bool HitTestCell(Point p, out int row, out int col)
    {
        row = col = -1;
        if (p.X < _rowHeaderW || p.Y < _headerH ||
            p.X >= _rowHeaderW + _viewW || p.Y >= _headerH + _viewH)
            return false;

        int c = ColumnAt(p.X - _rowHeaderW + ScrollX);
        int r = RowAt(p.Y - _headerH + ScrollY);
        if (c < 0 || r < 0) return false;

        row = RowShownAt(r);
        col = c;
        return true;
    }

    /// <summary>
    /// Is the point on a column border (in the column-header strip) or a row border
    /// (in the row-number strip)? Returns the index of the column / row that the border resizes.
    /// </summary>
    private bool HitTestBorder(Point p, out bool isColumn, out int index)
    {
        isColumn = false;
        index = -1;

        if (p.Y >= 0 && p.Y < _headerH && p.X >= _rowHeaderW && p.X < _rowHeaderW + _viewW)
        {
            int cx = p.X - _rowHeaderW + ScrollX;
            int c = ColumnAt(cx);
            if (c < 0) return false;

            if (_colLeft[c + 1] - cx <= BorderGrab) { isColumn = true; index = c; return true; }
            if (c > 0 && cx - _colLeft[c] <= BorderGrab) { isColumn = true; index = c - 1; return true; }
            return false;
        }

        if (p.X >= 0 && p.X < _rowHeaderW && p.Y >= _headerH && p.Y < _headerH + _viewH)
        {
            int cy = p.Y - _headerH + ScrollY;
            int r = RowAt(cy);
            if (r < 0) return false;

            if (_rowTop[r + 1] - cy <= BorderGrab) { index = RowShownAt(r); return true; }
            if (r > 0 && cy - _rowTop[r] <= BorderGrab) { index = RowShownAt(r - 1); return true; }
        }
        return false;
    }

    /// <summary>Cell rectangle in client coordinates (includes the grid-line pixel).</summary>
    private Rectangle CellRect(int row, int col)
    {
        int position = PositionOf(row);
        return new(_rowHeaderW + _colLeft[col] - ScrollX,
            _headerH + _rowTop[position] - ScrollY,
            _colLeft[col + 1] - _colLeft[col],
            _rowTop[position + 1] - _rowTop[position]);
    }

    // ════════════════════════════════════════════════════════════════════
    //  Painting
    // ════════════════════════════════════════════════════════════════════

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);

        int rows = _rowCount;
        int cols = _colLeft.Length - 1;
        int sx = ScrollX, sy = ScrollY;
        var data = new Rectangle(_rowHeaderW, _headerH, _viewW, _viewH);

        // Which rows and columns intersect the viewport?
        bool anyCols = cols > 0 && _viewW > 0;
        int c0 = 0, c1 = -1;
        if (anyCols)
        {
            c0 = ColumnAt(sx);
            c1 = ColumnAt(Math.Min(sx + _viewW - 1, _contentW - 1));
            anyCols = c0 >= 0 && c1 >= 0;
        }

        bool any = rows > 0 && anyCols && _viewH > 0;
        int r0 = 0, r1 = -1;
        if (any)
        {
            r0 = RowAt(sy);
            r1 = RowAt(Math.Min(sy + _viewH - 1, _contentH - 1));
            any = r0 >= 0 && r1 >= 0;
        }

        // Paint order matters: data first, then the frozen headers on top of it. Cells that are
        // partly scrolled under a header are simply covered, so no clipping is needed.

        // ── data area ──────────────────────────────────────────────────
        var selected = Selected;
        if (any)
        {
            using var selectedBack = new SolidBrush(BlockTint);
            using var foundBack = new SolidBrush(Theme.FoundBack);
            int gridRight = Math.Min(data.Right, _rowHeaderW + _contentW - sx);
            int gridBottom = Math.Min(data.Bottom, _headerH + _contentH - sy);

            using (var gridPen = new Pen(GridLineColor))
            {
                for (int r = r0; r <= r1; r++)
                {
                    int y = _headerH + _rowTop[r + 1] - sy - 1;
                    g.DrawLine(gridPen, data.Left, y, gridRight, y);
                }
                for (int c = c0; c <= c1; c++)
                {
                    int x = _rowHeaderW + _colLeft[c + 1] - sx - 1;
                    g.DrawLine(gridPen, x, data.Top, x, gridBottom);
                }
            }

            for (int v = r0; v <= r1; v++)
            {
                int y = _headerH + _rowTop[v] - sy;
                int h = _rowTop[v + 1] - _rowTop[v];
                int r = RowShownAt(v);
                for (int c = c0; c <= c1; c++)
                {
                    if (_editing && r == _curRow && c == _curCol) continue; // drawn by DrawEditor
                    if (c == _model.NameColumn)
                        using (var nameBack = new SolidBrush(Theme.NameBack))
                            g.FillRectangle(nameBack, _rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1, h - 1);
                    // A cell that does not follow its column's formula is tinted and cornered, so it can't go unnoticed.
                    if (_model.IsException(r, c))
                        DrawException(g, new Rectangle(_rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1, h - 1));
                    if (_highlighted.Length > 0 && Finder.Matches(_model, r, c, _highlighted))
                        g.FillRectangle(foundBack, _rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1 - (_model.IsException(r, c) ? ExceptionMarkSize : 0), h - 1);
                    if (InBlock(v, c) && (r != _curRow || c != _curCol)) // the current one stays white: it is what typing goes into
                        g.FillRectangle(selectedBack, _rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1, h - 1);
                    if (_model.IsChips(c) && _model.LinkItems(r, c) is { Count: > 0 } items)
                    {
                        DrawChips(g, items,
                            new Rectangle(_rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1, h - 1), data.Right);
                        continue;
                    }
                    string text = _model.GetDisplay(r, c);
                    if (text.Length == 0) continue;
                    int x = _rowHeaderW + _colLeft[c] - sx;
                    if (_model.ShowsNumber(r, c))
                        DrawNumber(g, text, new Rectangle(x, y, _colLeft[c + 1] - _colLeft[c], h - 1), data, CellTextColor(r, c));
                    else
                        DrawCellLines(g, text, x, y, _colLeft[c + 1] - _colLeft[c], h - 1, data.Right, CellTextColor(r, c));
                }
            }

            int current = PositionOf(_curRow);
            if (current >= r0 && current <= r1 && _curCol >= c0 && _curCol <= c1)
            {
                var cell = CellRect(_curRow, _curCol);
                if (_editing) DrawEditor(g, cell);
                if (_editing || !_hasBlock) DrawSelection(g, cell);
            }
            if (_hasBlock) DrawSelection(g, BlockRect(selected));
            if (_editing && _picked is { } picked) DrawPicked(g, picked.Row, picked.Col, gridBottom);
            if (!_editing && !_hasBlock) // where the current cell gets its values, which needn't be the row above it
                foreach (var source in _model.SourcesOf(_curRow, _curCol)) DrawPicked(g, source.Row, source.Column, gridBottom);

            DrawFill(g);
        }

        // ── frozen headers ─────────────────────────────────────────────
        using var headerBack = new SolidBrush(HeaderBackColor);
        using var activeBack = new SolidBrush(HeaderActiveColor);
        using var linePen = new Pen(GridLineColor);
        var headerFont = _headerFont ?? Font;
        var headerBand = new Rectangle(_rowHeaderW, 0, _viewW, _headerH);

        // column headers
        g.FillRectangle(headerBack, 0, 0, ClientSize.Width, _headerH);
        if (anyCols)
        {
            for (int c = c0; c <= c1; c++)
            {
                int x = _rowHeaderW + _colLeft[c] - sx;
                int w = _colLeft[c + 1] - _colLeft[c];
                if (c == _curCol || (c >= selected.Left && c <= selected.Right))
                {
                    var active = Rectangle.Intersect(new Rectangle(x, 0, w - 1, _headerH - 1), headerBand);
                    if (active.Width > 0 && active.Height > 0) g.FillRectangle(activeBack, active);
                }
                // A column that holds formulas is marked with an f, so calculated columns stand out at a glance.
                bool marked = w >= FormulaMarkMinWidth && (_model.GetFormulaCount(c) > 0 || _model.Columns[c].Formula != null);
                string header = ViewMark(c) + _model.Columns[c].Header;
                if (c == _model.NameColumn)
                    DrawNameHeader(g, header, headerFont, x, w, marked ? w - FormulaMarkWidth : w, _headerH - 1, headerBand);
                else
                    DrawHeaderText(g, (_model.IsBacklinks(c) ? "\u2190 " : string.Empty) + header, headerFont, x, marked ? w - FormulaMarkWidth : w, _headerH - 1, data.Right);
                if (marked) DrawFormulaMark(g, headerFont, x + w - FormulaMarkWidth - 1, _headerH - 1, data.Right,
                    c == _model.NameColumn ? Color.White : Theme.FormulaText);
                if (x + w - 1 < data.Right) g.DrawLine(linePen, x + w - 1, 0, x + w - 1, _headerH - 1);
            }
        }
        g.DrawLine(linePen, 0, _headerH - 1, ClientSize.Width, _headerH - 1);

        // row headers (row numbers)
        g.FillRectangle(headerBack, 0, _headerH, _rowHeaderW, Math.Max(0, ClientSize.Height - _headerH));
        if (any)
        {
            var failing = _model.GetValidationReport().FailingRows; // rows that break a validation
            using var failBack = new SolidBrush(Theme.ValidationBack);
            for (int v = r0; v <= r1; v++)
            {
                int y = _headerH + _rowTop[v] - sy;
                int h = _rowTop[v + 1] - _rowTop[v];
                int r = RowShownAt(v);
                bool failed = failing.Contains(r);
                if (failed) g.FillRectangle(failBack, 0, y, _rowHeaderW - 1, h - 1);
                else if (r == _curRow || (v >= selected.Top && v <= selected.Bottom)) g.FillRectangle(activeBack, 0, y, _rowHeaderW - 1, h - 1);
                TextRenderer.DrawText(g, (r + 1).ToString(), headerFont,
                    new Rectangle(0, y + TopPad, _rowHeaderW - 1, _lineH), failed ? Color.White : _model.View.IsActive ? Theme.ViewRowNumber : HeaderTextColor, RowNumberText);
                g.DrawLine(linePen, 0, y + h - 1, _rowHeaderW - 1, y + h - 1);
            }
        }
        g.DrawLine(linePen, _rowHeaderW - 1, _headerH, _rowHeaderW - 1, ClientSize.Height);

        // top-left corner (covers any row-number text that scrolled up into it)
        g.FillRectangle(headerBack, 0, 0, _rowHeaderW, _headerH);
        g.DrawLine(linePen, 0, _headerH - 1, _rowHeaderW, _headerH - 1);
        g.DrawLine(linePen, _rowHeaderW - 1, 0, _rowHeaderW - 1, _headerH);

        // strip under the data area (hides overflow text, fills the corners beside the scroll bar)
        int stripH = ClientSize.Height - data.Bottom;
        if (_showH && stripH > 0)
        {
            using var chrome = new SolidBrush(SystemColors.Control);
            g.FillRectangle(chrome, 0, data.Bottom, ClientSize.Width, stripH);
        }

        base.OnPaint(e);
    }

    /// <summary>What goes before a column's name to say it is sorted by or filtered.</summary>
    private string ViewMark(int column) =>
        string.Concat(_model.View.Sorts.Where(s => s.Column == column).Select(s => s.Descending ? "\u25BC " : "\u25B2 ")) +
        (_model.View.IsColumnFiltered(column) ? "\u25BD " : string.Empty);

    private const int ExceptionMarkSize = 8;

    private static void DrawException(Graphics g, Rectangle cell)
    {
        using var back = new SolidBrush(Theme.ExceptionBack);
        g.FillRectangle(back, cell);
        using var mark = new SolidBrush(Theme.ExceptionMark);
        const int size = ExceptionMarkSize;
        g.FillPolygon(mark, new[]
        {
            new Point(cell.Right - size, cell.Top), new Point(cell.Right, cell.Top), new Point(cell.Right, cell.Top + size)
        });
    }

    /// <summary>
    /// Draws a (possibly multi-line) cell value, one line at a time so the line pitch matches the
    /// editor exactly. The right edge is limited to the viewport so text never bleeds into the
    /// scroll-bar column; the ellipsis is only used when the whole cell width is visible.
    /// </summary>
    private void DrawCellLines(Graphics g, string text, int cellX, int cellY, int cellW, int cellH, int limitRight, Color color)
    {
        int left = cellX + CellPad;
        int right = cellX + cellW - CellPad - 1;
        bool clipped = right > limitRight;
        if (clipped) right = limitRight;
        if (right <= left) return;
        var flags = clipped ? TopClipped : TopEllipsis;

        int y = cellY + TopPad;
        int bottom = cellY + cellH;
        int start = 0;
        while (start <= text.Length)
        {
            int h = Math.Min(_lineH, bottom - y); // a line cut off by a short row is clipped, not skipped
            if (h <= 0) break;

            int nl = text.IndexOf('\n', start);
            int end = nl < 0 ? text.Length : nl;
            bool last = nl >= 0 && bottom - (y + _lineH) < _lineH / 3; // no room for the next: say that there is more
            if (end > start || last)
            {
                string line = (start == 0 && nl < 0) ? text : text.Substring(start, end - start);
                if (last) line += line.Length == 0 ? "\u2026" : " \u2026";
                TextRenderer.DrawText(g, line, Font, new Rectangle(left, y, right - left, h), color, flags);
            }

            if (nl < 0 || last) break;
            start = nl + 1;
            y += _lineH;
        }
    }

    /// <summary>Draws a number against the right edge of its cell, where digits line up. Nothing is drawn outside the data area.</summary>
    private void DrawNumber(Graphics g, string text, Rectangle cell, Rectangle data, Color color)
    {
        var place = new Rectangle(cell.X + CellPad, cell.Y + TopPad, cell.Width - 2 * CellPad - 1, Math.Min(_lineH, cell.Height - TopPad));
        if (place.Width <= 0 || place.Height <= 0) return;
        if (place.Right <= data.Right)
        {
            TextRenderer.DrawText(g, text, Font, place, color, TopEllipsis | TextFormatFlags.Right);
            return;
        }

        var before = g.Save();
        g.IntersectClip(data);
        TextRenderer.DrawText(g, text, Font, place, color, TopEllipsis | TextFormatFlags.Right | TextFormatFlags.PreserveGraphicsClipping);
        g.Restore(before);
    }

    /// <summary>Ordinary text, a formula's result, or a formula's error.</summary>
    private Color CellTextColor(int row, int col)
    {
        if (_model.IsBacklinks(col)) return Theme.LinkText;
        if (_model.IsLink(col) && _model.GetCellError(row, col) == null)
            return _model.DescribeLink(row, col).State == LinkState.Broken ? Theme.ErrorText : Theme.LinkText;
        if (!_model.IsFormula(row, col)) return ForeColor;
        if (_model.IsWaiting(row, col)) return Theme.WaitingText;
        return _model.GetCellError(row, col) != null ? Theme.ErrorText : Theme.FormulaText;
    }

    /// <summary>Where a block of cells is, cut off a little way out of sight: a whole column can be a million pixels high.</summary>
    private Rectangle BlockRect(Block block)
    {
        int left = Math.Max(_rowHeaderW + _colLeft[block.Left] - ScrollX, -10);
        int right = Math.Min(_rowHeaderW + _colLeft[block.Right + 1] - ScrollX, ClientSize.Width + 10);
        int top = Math.Max(_headerH + _rowTop[block.Top] - ScrollY, -10);
        int bottom = Math.Min(_headerH + _rowTop[block.Bottom + 1] - ScrollY, ClientSize.Height + 10);
        return Rectangle.FromLTRB(left, top, Math.Max(left, right), Math.Max(top, bottom));
    }

    private void DrawSelection(Graphics g, Rectangle cells)
    {
        if (cells.Width < 4 || cells.Height < 4) return; // scrolled out of sight
        using var border = new Pen(Focused ? AccentColor : Color.Gray, 2f);
        g.DrawRectangle(border, cells.X + 1, cells.Y + 1, cells.Width - 3, cells.Height - 3);
    }

    /// <summary>The fill handle on the selection and, while it is dragged, an outline of the cells to be filled.</summary>
    private void DrawFill(Graphics g)
    {
        if (!ShowsFillHandle) return;

        var source = Selected;
        if (_filling && PositionOf(_fillRow) is var to && to >= 0 && (to < source.Top || to > source.Bottom))
        {
            var box = BlockRect(source with { Top = Math.Min(source.Top, to), Bottom = Math.Max(source.Bottom, to) });
            using var dashed = new Pen(AccentColor, 2f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            if (box.Width > 3 && box.Height > 3) g.DrawRectangle(dashed, box.X + 1, box.Y + 1, box.Width - 3, box.Height - 3);
        }

        var handle = FillHandleRect();
        using var fill = new SolidBrush(Focused ? AccentColor : Color.Gray);
        using var rim = new Pen(BackColor);
        g.FillRectangle(fill, handle);
        g.DrawRectangle(rim, handle.X - 1, handle.Y - 1, handle.Width + 1, handle.Height + 1);
    }

    private static void DrawFormulaMark(Graphics g, Font font, int left, int height, int limitRight, Color color)
    {
        if (left + FormulaMarkWidth > limitRight) return; // the column is scrolled partly out of view
        TextRenderer.DrawText(g, "\u0192", font, new Rectangle(left, 0, FormulaMarkWidth, height),
                              color, MiddleClipped | TextFormatFlags.HorizontalCenter);
    }

    /// <summary>The reserved Name column has a solid header, so it can't be taken for an ordinary one.</summary>
    private static void DrawNameHeader(
        Graphics g, string text, Font font, int cellX, int cellW, int textW, int cellH, Rectangle band)
    {
        var box = Rectangle.Intersect(new Rectangle(cellX, 0, cellW - 1, cellH), band);
        if (box.Width <= 0) return;
        using (var back = new SolidBrush(Theme.NameHeaderBack)) g.FillRectangle(back, box);

        int left = cellX + CellPad;
        int right = Math.Min(cellX + textW - CellPad - 1, band.Right);
        if (right <= left) return;
        using var bold = new Font(font, FontStyle.Bold);
        TextRenderer.DrawText(g, "\u25C6 " + text, bold, new Rectangle(left, 0, right - left, cellH), Color.White, MiddleEllipsis);
    }

    private static void DrawHeaderText(Graphics g, string text, Font font, int cellX, int cellW, int cellH, int limitRight)
    {
        int left = cellX + CellPad;
        int right = cellX + cellW - CellPad - 1;
        bool clipped = right > limitRight;
        if (clipped) right = limitRight;
        if (right <= left) return;

        TextRenderer.DrawText(g, text, font, new Rectangle(left, 0, right - left, cellH),
                              HeaderTextColor, clipped ? MiddleClipped : MiddleEllipsis);
    }

    /// <summary>Draws the cell being edited: background, selection, lines of text, caret.</summary>
    private void DrawEditor(Graphics g, Rectangle cell)
    {
        var box = new Rectangle(cell.X, cell.Y, cell.Width - 1, cell.Height - 1);
        using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, box);

        int innerX = box.X + CellPad;
        int innerW = Math.Max(1, box.Width - 2 * CellPad);
        int textTop = box.Y + TopPad;
        int capLines = Math.Max(1, (box.Height - TopPad) / _lineH);
        int selStart = SelStart, selEnd = SelEnd;

        string[] lines = _text.Split('\n');
        int lineStart = 0; // index in _text of the first character of the current line
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int lineEnd = lineStart + line.Length; // index of this line's '\n' (or the end of the text)

            if (i >= _editTopLine && i < _editTopLine + capLines)
            {
                int y = textTop + (i - _editTopLine) * _lineH;

                // selection highlight for this line
                if (selEnd > lineStart && selStart <= lineEnd)
                {
                    int colFrom = Math.Max(selStart, lineStart) - lineStart;
                    int colTo = Math.Min(selEnd, lineEnd) - lineStart;
                    if (selEnd > lineEnd && i < lines.Length - 1) colTo++; // the line break itself is selected
                    int x0 = Math.Max(colFrom - _editScroll, 0) * _charW;
                    int x1 = Math.Min((colTo - _editScroll) * _charW, innerW);
                    if (x1 > x0)
                    {
                        using var sel = new SolidBrush(SelectionColor);
                        g.FillRectangle(sel, innerX + x0, y, x1 - x0, _lineH);
                    }
                }

                // text, scrolled by whole characters and clipped to the cell by the draw rectangle
                if (_editScroll < line.Length)
                    TextRenderer.DrawText(g, line.Substring(_editScroll), Font,
                        new Rectangle(innerX, y, innerW, _lineH), ForeColor, TopClipped);
            }

            lineStart = lineEnd + 1;
        }

        // caret
        if (_caretVisible && Focused && !_editingInBar)
        {
            int caretLine = LineIndexOf(_caret);
            if (caretLine >= _editTopLine && caretLine < _editTopLine + capLines)
            {
                int caretCol = _caret - LineStart(_caret);
                int x = innerX + (caretCol - _editScroll) * _charW;
                int y = textTop + (caretLine - _editTopLine) * _lineH;
                using var pen = new Pen(ForeColor);
                g.DrawLine(pen, x, y + 1, x, y + _lineH - 2);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  Keyboard
    // ════════════════════════════════════════════════════════════════════

    // Without this, arrows/Tab/Enter/Esc would be eaten by dialog navigation instead of reaching OnKeyDown.
    protected override bool IsInputKey(Keys keyData)
    {
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Left:
            case Keys.Right:
            case Keys.Up:
            case Keys.Down:
            case Keys.Home:
            case Keys.End:
            case Keys.PageUp:
            case Keys.PageDown:
            case Keys.Tab:
            case Keys.Enter:
            case Keys.Escape:
            case Keys.Delete:
            case Keys.Back:
            case Keys.F2:
                return true;
            default:
                return base.IsInputKey(keyData);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Menu) _altUsed = false;
        if (e.Handled) return;

        if (_filling) // Esc abandons the drag; other keys wait until it is over
        {
            if (e.KeyCode == Keys.Escape) CancelFill();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        bool handled = _editing ? HandleEditKey(e) : HandleNavigationKey(e);
        if (handled)
        {
            _altUsed |= e.Alt;
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    // Windows isn't told of a key that was handled here, so it would take Alt+Enter for Alt alone and go to the menu bar.
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode != Keys.Menu || !_altUsed) return;
        _altUsed = false;
        e.Handled = true;
    }

    // Typed characters arrive here (after KeyDown). Control keys are filtered out.
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (e.Handled || _filling || char.IsControl(e.KeyChar)) return;
        if (_model.RowCount == 0 || _model.ColumnCount == 0) return;

        if (!_editing && PicksLink)
        {
            OpenPicker(e.KeyChar.ToString());
            e.Handled = true;
            return;
        }
        if (!_editing) BeginEdit(replace: true); // typing over a selected cell replaces its content
        ReplaceRange(SelStart, SelEnd, e.KeyChar.ToString());
        e.Handled = true;
    }

    /// <summary>Ctrl+Enter inserts a row below the current one, Ctrl+Shift+Enter above it.</summary>
    private bool HandleInsertRowKey(KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter || !e.Control || e.Alt || _model.ColumnCount == 0) return false;
        InsertRowBeside(above: e.Shift);
        return true;
    }

    private bool HandleNavigationKey(KeyEventArgs e)
    {
        if (HandleInsertRowKey(e)) return true; // works on a table with no rows too
        if (e.Control && (e.KeyCode is Keys.Z or Keys.Y)) // and these when no table is left
        {
            if (e.KeyCode == Keys.Z) Undo();
            else Redo();
            return true;
        }
        if (_model.RowCount == 0 || _model.ColumnCount == 0) return false;

        bool ctrl = e.Control, shift = e.Shift;
        int cols = _model.ColumnCount;
        int page = Math.Max(1, _viewH / _rowH - 1);
        if (HandleSelectionKey(e, page)) return true;

        switch (e.KeyCode)
        {
            case Keys.Left: SelectCell(_curRow, _curCol - 1); return true;
            case Keys.Right: SelectCell(_curRow, _curCol + 1); return true;
            case Keys.Up: SelectCell(RowFromCurrent(-1), _curCol); return true;
            case Keys.Down: SelectCell(RowFromCurrent(1), _curCol); return true;
            case Keys.PageUp: SelectCell(RowFromCurrent(-page), _curCol); return true;
            case Keys.PageDown: SelectCell(RowFromCurrent(page), _curCol); return true;
            case Keys.Home: SelectCell(ctrl ? RowShownAt(0) : _curRow, 0); return true;
            case Keys.End: SelectCell(ctrl ? RowShownAt(_model.View.Count - 1) : _curRow, cols - 1); return true;
            case Keys.Enter:
                if (!StepInBlock(shift ? -1 : 1, across: false)) SelectCell(RowFromCurrent(shift ? -1 : 1), _curCol);
                return true;
            case Keys.Tab: StepHorizontally(shift ? -1 : 1); return true;
            case Keys.F2 when shift: EditRowRequested?.Invoke(this, EventArgs.Empty); return true;
            case Keys.F2 when ctrl: EditInWindowRequested?.Invoke(); return true;
            case Keys.F2: BeginEdit(replace: false); return true;

            case Keys.OemMinus when ctrl:
            case Keys.Subtract when ctrl:
                DeleteRows();
                return true;

            case Keys.Delete:
            case Keys.Back:
                ClearSelected();
                return true;

            case Keys.C when ctrl:
                CopySelected();
                return true;
            case Keys.X when ctrl:
                CopySelected();
                ClearSelected();
                return true;
            case Keys.V when ctrl:
                Paste();
                return true;
        }
        return false;
    }

    private bool HandleEditKey(KeyEventArgs e)
    {
        bool ctrl = e.Control, shift = e.Shift;
        int page = Math.Max(1, _viewH / _rowH - 1);
        if (HandleInsertRowKey(e)) return true;

        switch (e.KeyCode)
        {
            // Shift+F2 finishes the edit and opens the whole row as text.
            case Keys.F2 when shift:
                CommitEdit();
                EditRowRequested?.Invoke(this, EventArgs.Empty);
                return true;

            // Ctrl+F2 goes on with it in a window.
            case Keys.F2 when ctrl:
                EditInWindowRequested?.Invoke();
                return true;

            // Alt+Enter starts a new line, as in Excel, and so does Shift+Enter; plain Enter finishes the edit and moves down.
            case Keys.Enter:
                if (shift || e.Alt) ReplaceRange(SelStart, SelEnd, "\n");
                else if (!StepInBlock(1, across: false)) SelectCell(RowFromCurrent(1), _curCol);
                return true;

            // F2 switches the arrow keys between picking cells and moving the caret.
            case Keys.F2:
                _arrowsPick = !_arrowsPick;
                return true;

            case Keys.Left or Keys.Right or Keys.Up or Keys.Down when !ctrl && !shift && !e.Alt && _arrowsPick && CanPick:
                PickNeighbour(e.KeyCode);
                return true;

            // These finish the edit (SelectCell commits) and move.
            case Keys.Tab: StepHorizontally(shift ? -1 : 1); return true;
            case Keys.PageUp: SelectCell(RowFromCurrent(-page), _curCol); return true;
            case Keys.PageDown: SelectCell(RowFromCurrent(page), _curCol); return true;
            case Keys.Escape: CancelEdit(); return true;

            case Keys.Up or Keys.Down when _editingInBar && StepInBar != null:
                SetCaret(StepInBar(e.KeyCode == Keys.Up ? -1 : 1), shift);
                return true;

            // Up/Down move between the lines of a multi-line cell; from the first/last line
            // they finish the edit and move to the neighbouring cell.
            case Keys.Up:
                if (!MoveCaretVertically(-1, shift) && !shift) SelectCell(RowFromCurrent(-1), _curCol);
                return true;
            case Keys.Down:
                if (!MoveCaretVertically(1, shift) && !shift) SelectCell(RowFromCurrent(1), _curCol);
                return true;

            // Caret movement; Shift extends the selection, Ctrl jumps by word.
            case Keys.Left:
                if (!shift && HasSelection) SetCaret(SelStart, false);
                else SetCaret(ctrl ? WordLeft(_caret) : _caret - 1, shift);
                return true;
            case Keys.Right:
                if (!shift && HasSelection) SetCaret(SelEnd, false);
                else SetCaret(ctrl ? WordRight(_caret) : _caret + 1, shift);
                return true;
            case Keys.Home: SetCaret(ctrl ? 0 : LineStart(_caret), shift); return true;
            case Keys.End: SetCaret(ctrl ? _text.Length : LineEnd(_caret), shift); return true;

            // Deleting
            case Keys.Back:
                if (HasSelection) ReplaceRange(SelStart, SelEnd, string.Empty);
                else if (_caret > 0) ReplaceRange(ctrl ? WordLeft(_caret) : _caret - 1, _caret, string.Empty);
                return true;
            case Keys.Delete:
                if (HasSelection) ReplaceRange(SelStart, SelEnd, string.Empty);
                else if (_caret < _text.Length) ReplaceRange(_caret, ctrl ? WordRight(_caret) : _caret + 1, string.Empty);
                return true;

            // Select all / clipboard
            case Keys.A when ctrl:
                _anchor = 0;
                SetCaret(_text.Length, true);
                return true;
            case Keys.C when ctrl:
                if (HasSelection) CopyText(_text.Substring(SelStart, SelEnd - SelStart));
                return true;
            case Keys.X when ctrl:
                if (HasSelection)
                {
                    CopyText(_text.Substring(SelStart, SelEnd - SelStart));
                    ReplaceRange(SelStart, SelEnd, string.Empty);
                }
                return true;
            case Keys.V when ctrl:
                ReplaceRange(SelStart, SelEnd, GetClipboard());
                return true;

            // Swallow cell-level undo/redo while a cell is open.
            case Keys.Z when ctrl:
            case Keys.Y when ctrl:
                return true;
        }
        return false;
    }

    /// <summary>Tab / Shift+Tab: next or previous cell, wrapping across rows.</summary>
    private void StepHorizontally(int direction)
    {
        CommitEdit();
        if (StepInBlock(direction, across: true)) return;
        int position = PositionOf(_curRow), col = _curCol + direction;
        if (col >= _model.ColumnCount) { col = 0; position++; }
        else if (col < 0) { col = _model.ColumnCount - 1; position--; }
        // On to another row, the column that Exceler numbers is passed over: nothing has to be typed there.
        if (position != PositionOf(_curRow) && col == _model.RowNumberColumn && _model.ColumnCount > 1)
            col += direction > 0 ? (col == 0 ? 1 : 0) : (col == _model.ColumnCount - 1 ? -1 : 0);
        if (position < 0) return;
        if (position >= _model.View.Count) InsertRow(int.MaxValue, column: col); // Tab past the last cell starts a new row
        else SelectCell(RowShownAt(position), col);
    }

    /// <summary>Moves the caret up or down a line inside the edited text. False if there is no such line.</summary>
    private bool MoveCaretVertically(int delta, bool extendSelection)
    {
        int target = LineIndexOf(_caret) + delta;
        if (target < 0 || target >= TextLines.CountLines(_text)) return false;

        int start = StartOfLine(target);
        int length = LineEnd(start) - start;
        int wanted = _desiredCol; // SetCaret overwrites it, so keep it for the next Up/Down

        SetCaret(start + Math.Min(wanted, length), extendSelection);
        _desiredCol = wanted;
        return true;
    }

    // ════════════════════════════════════════════════════════════════════
    //  Mouse
    // ════════════════════════════════════════════════════════════════════

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        bool wasEditing = _editing, headerClicked = _headerClicked;
        _headerPressed = -1;
        _headerClicked = false;
        ResetHover();
        CancelFill(); // a second button pressed during a drag abandons it
        EndBlockDrag();
        Focus();

        if (e.Button == MouseButtons.Right)
        {
            int headerCol = HitTestColumnHeader(e.Location);
            if (headerCol >= 0)
            {
                SelectColumn(headerCol);
                return;
            }
            int headerRow = HitTestRowHeader(e.Location);
            if (headerRow >= 0)
            {
                // On one of several selected rows, the menu is about them all.
                if (!(_hasBlock && InBlock(PositionOf(headerRow), Selected.Left))) PressRow(headerRow, e.Location, shift: false);
                else CommitEdit();
                EndBlockDrag();
                return;
            }
            if (HitTestCell(e.Location, out int rightRow, out int rightCol))
            {
                if (InBlock(PositionOf(rightRow), rightCol)) CommitEdit();
                else if (!(_editing && rightRow == _curRow && rightCol == _curCol))
                    SelectCell(rightRow, rightCol);
                return;
            }
            CommitEdit();
            return;
        }

        if (e.Button != MouseButtons.Left) return;

        // Header border: drag to resize, double-click to auto-fit.
        if (HitTestBorder(e.Location, out bool isColumn, out int border))
        {
            if (e.Clicks >= 2)
            {
                if (isColumn) AutoFitColumn(border); else AutoFitRow(border);
            }
            else if (isColumn)
            {
                _resizeKind = ResizeKind.Column;
                _resizeIndex = border;
                _resizeStartPos = e.X;
                _resizeStartSize = _model.Columns[border].Width;
            }
            else
            {
                _resizeKind = ResizeKind.Row;
                _resizeIndex = border;
                _resizeStartPos = e.Y;
                _resizeStartSize = CellRect(border, 0).Height;
            }
            return;
        }

        // Fill handle: drag to fill up or down, double-click to fill the blanks below.
        if (HitTestFillHandle(e.Location))
        {
            if (e.Clicks >= 2)
                FillBlanksDown();
            else
            {
                _filling = true;
                _fillRow = RowShownAt(Selected.Bottom);
                _fillPoint = e.Location;
                Cursor = Cursors.Cross;
            }
            return;
        }

        if (!HitTestCell(e.Location, out int row, out int col))
        {
            int headerCol = HitTestColumnHeader(e.Location);
            if (headerCol >= 0)
            {
                if (TryPick(-1, headerCol)) return;
                if (e.Clicks == 2 && !ShiftDown)
                {
                    // The first click may have scrolled its column from under the pointer.
                    if (headerClicked) headerCol = _curCol;
                    if (headerClicked) HeaderClickTakenBack?.Invoke();
                    BeginRename(headerCol);
                    return;
                }
                SelectColumn(headerCol, toRow: false);
                // Clicking away from a cell being edited only finishes it.
                if (!wasEditing) (_headerPressed, _headerPoint) = (headerCol, e.Location);
            }
            else if (HitTestRowHeader(e.Location) is var headerRow && headerRow >= 0)
                PressRow(headerRow, e.Location, ShiftDown);
            else if (e.X < _rowHeaderW && e.Y < _headerH)
                SelectAll(); // the corner
            else
                CommitEdit(); // clicked empty space
            return;
        }

        // Click inside the cell that is being edited: move the caret / start a drag-selection.
        if (_editing && row == _curRow && col == _curCol)
        {
            PutCaretInBar(false);
            SetCaret(IndexFromPoint(e.Location), (ModifierKeys & Keys.Shift) == Keys.Shift);
            _dragSelecting = true;
            return;
        }

        // Click on another cell while a formula waits for a name: use the cell in it.
        if (TryPick(row, col)) return;

        if (ShiftDown)
        {
            PressFarCell(row, col, e.Location);
            return;
        }

        if (e.Clicks >= 2 && _clickMovedRows) (row, col) = (_curRow, _curCol); // the cell that the first click was on
        SelectCell(row, col);
        _clickMovedRows = e.Clicks < 2 && row != _curRow;
        if (e.Clicks >= 2) // double-click: open the cell for editing, or follow the link clicked on
        {
            if (ChipAt(row, col, e.Location) is { Row: >= 0 } chip)
            {
                BeginInvoke(() => Follow(chip));
                return;
            }
            BeginEdit(replace: false);
            if (_editing) SetCaret(IndexFromPoint(e.Location), false);
        }
        else BeginBlockDrag(BlockDrag.Cells, e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_filling)
        {
            _fillPoint = e.Location;
            UpdateFillRow();
            _dragScroll.Enabled = e.Y < _headerH || e.Y >= _headerH + _viewH;
            return;
        }

        if (_resizeKind == ResizeKind.Column)
        {
            _model.SetColumnWidth(_resizeIndex, _resizeStartSize + e.X - _resizeStartPos);
            return;
        }
        if (_resizeKind == ResizeKind.Row)
        {
            // Math.Max keeps a drag past zero from turning into "automatic height".
            _model.SetRowHeight(_resizeIndex,
                Math.Max(GridModel.MinRowHeight, _resizeStartSize + e.Y - _resizeStartPos));
            return;
        }

        if (_blockDrag != BlockDrag.None && e.Button == MouseButtons.Left)
        {
            DragBlockTo(e.Location);
            return;
        }

        if (_dragSelecting && _editing && e.Button == MouseButtons.Left)
        {
            SetCaret(IndexFromPoint(e.Location), true);
            return;
        }

        Cursor = HitTestBorder(e.Location, out bool overColumn, out _)
            ? (overColumn ? Cursors.SizeWE : Cursors.SizeNS)
            : HitTestFillHandle(e.Location) ? Cursors.Cross
            : _editing && (HitTestCell(e.Location, out int overRow, out int overCol) ? overRow != _curRow || overCol != _curCol : HitTestColumnHeader(e.Location) >= 0) && CanPick
                ? Cursors.Cross : Cursors.Default;

        UpdateHover(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _resizeKind = ResizeKind.None;
        _dragSelecting = false;
        EndBlockDrag();

        if (_headerPressed >= 0 && e.Button == MouseButtons.Left)
        {
            // Measured from where it was pressed: selecting the column may have scrolled it from under the pointer.
            int column = _headerPressed;
            _headerPressed = -1;
            if (e.Y >= 0 && e.Y < _headerH && Math.Abs(e.X - _headerPoint.X) <= 2 * SystemInformation.DragSize.Width)
            {
                _headerClicked = true;
                HeaderClicked?.Invoke(column, (ModifierKeys & Keys.Shift) == Keys.Shift);
            }
            return;
        }

        if (_filling && e.Button == MouseButtons.Left)
        {
            int toRow = _fillRow;
            CancelFill();
            FillTo(toRow);
            return;
        }

        if (e.Button == MouseButtons.Right)
        {
            int headerCol = HitTestColumnHeader(e.Location);
            if (headerCol >= 0)
            {
                ColumnContextMenuRequested?.Invoke(this, new ColumnContextMenuEventArgs(headerCol, isHeader: true, e.Location));
                return;
            }

            if (HitTestCell(e.Location, out int cellRow, out int cellCol))
            {
                ColumnContextMenuRequested?.Invoke(this, new ColumnContextMenuEventArgs(cellCol, isHeader: false, e.Location, cellRow));
                return;
            }

            int headerRow = HitTestRowHeader(e.Location);
            if (headerRow >= 0)
            {
                ColumnContextMenuRequested?.Invoke(this, new ColumnContextMenuEventArgs(-1, isHeader: false, e.Location, headerRow));
                return;
            }

            bool inHeaderStrip = e.Y >= 0 && e.Y < _headerH && e.X >= _rowHeaderW;
            ColumnContextMenuRequested?.Invoke(this, new ColumnContextMenuEventArgs(-1, inHeaderStrip, e.Location));
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ResetHover();
        if (_resizeKind == ResizeKind.None) Cursor = Cursors.Default;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        ResetHover();
        int lines = SystemInformation.MouseWheelScrollLines;
        int step = lines < 0 ? Math.Max(_rowH, _viewH) : lines * _rowH; // -1 means "one page"
        int distance = -e.Delta * step / 120;

        if ((ModifierKeys & Keys.Shift) == Keys.Shift) ScrollBy(distance, 0);
        else ScrollBy(0, distance);
        if (_filling) UpdateFillRow();
        if (_blockDrag != BlockDrag.None && _blockDragMoved) UpdateBlockDrag();
    }

    // Tilt-wheel / touchpad horizontal scrolling has no managed event, so handle the message.
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEHWHEEL)
        {
            int delta = unchecked((short)((long)m.WParam >> 16));
            ScrollBy(delta * _charW * 4 / 120, 0);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    private bool ShowsFillHandle =>
        !_editing && PositionOf(_curRow) >= 0 && _curCol < _colLeft.Length - 1 && Selected is var b &&
        Enumerable.Range(b.Left, b.Columns).Any(_model.CanFill);

    /// <summary>The fill handle, just inside the bottom-right corner of the selection.</summary>
    private Rectangle FillHandleRect()
    {
        var cell = CellRect(RowShownAt(Selected.Bottom), Selected.Right);
        return new Rectangle(cell.Right - FillHandleSize - 1, cell.Bottom - FillHandleSize - 1, FillHandleSize, FillHandleSize);
    }

    private bool HitTestFillHandle(Point p)
    {
        if (!ShowsFillHandle) return false;
        if (p.X < _rowHeaderW || p.X >= _rowHeaderW + _viewW || p.Y < _headerH || p.Y >= _headerH + _viewH) return false;

        var grab = FillHandleRect();
        grab.Inflate(FillHandleGrab, FillHandleGrab);
        return grab.Contains(p);
    }

    /// <summary>Extends the range being filled to the row level with the pointer (the nearest one, past either end).</summary>
    private void UpdateFillRow()
    {
        int position = PositionAtPointer(_fillPoint);
        if (position < 0 || RowShownAt(position) == _fillRow) return;
        int row = RowShownAt(position);

        _fillRow = row;
        Invalidate();
    }


    private void CancelFill()
    {
        if (!_filling) return;
        _filling = false;
        _dragScroll.Stop();
        Cursor = Cursors.Default;
        Invalidate();
    }

    /// <summary>Index in the edited text nearest to a client point (line from y, column from x).</summary>
    private int IndexFromPoint(Point p)
    {
        var cell = CellRect(_curRow, _curCol);

        int line = _editTopLine + FloorDiv(p.Y - (cell.Y + TopPad), _lineH);
        line = Math.Clamp(line, 0, TextLines.CountLines(_text) - 1);

        int start = StartOfLine(line);
        int length = LineEnd(start) - start;
        int column = _editScroll + FloorDiv(p.X - (cell.X + CellPad) + _charW / 2, _charW);
        return start + Math.Clamp(column, 0, length);
    }

    private static int FloorDiv(int a, int b)
    {
        int q = a / b;
        if (a % b != 0 && (a < 0) != (b < 0)) q--;
        return q;
    }

    // ════════════════════════════════════════════════════════════════════
    //  Focus and caret blinking
    // ════════════════════════════════════════════════════════════════════

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        CancelFill();
        EndBlockDrag();
        CommitEdit(); // so a Save button elsewhere sees the typed value
        Invalidate();
    }

    // ════════════════════════════════════════════════════════════════════
    //  Hover tips
    // ════════════════════════════════════════════════════════════════════

    /// <summary>Follows the pointer: when it rests on a formula cell or a column of formulas, a tip appears after a short pause.</summary>
    private void UpdateHover(Point p)
    {
        int row = -1, col = -1;
        if (!_editing)
        {
            int headerCol = HitTestColumnHeader(p);
            if (headerCol >= 0)
            {
                if (_model.GetFormulaCount(headerCol) > 0 || _model.Columns[headerCol].Formula != null ||
                    headerCol == _model.NameColumn || _model.IsLink(headerCol) || _model.IsBacklinks(headerCol)) col = headerCol;
            }
            else if (HitTestCell(p, out int r, out int c) && (_model.IsFormula(r, c) || _model.IsException(r, c) || _model.IsLink(c) || _model.IsBacklinks(c)))
            {
                row = r;
                col = c;
            }
        }

        if (col < 0) { ResetHover(); return; }

        _hoverPoint = p;
        if (row == _hoverRow && col == _hoverCol) return; // still on the same thing: keep waiting, or keep showing

        ResetHover();
        _hoverRow = row;
        _hoverCol = col;
        _hoverTimer.Start();
    }

    private void ResetHover()
    {
        _hoverTimer.Stop();
        if (_hoverShown)
        {
            _hoverTip.Hide(this);
            _hoverShown = false;
        }
        _hoverRow = _hoverCol = -1;
    }

    private void OnHoverTick(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        if (_editing || _hoverCol < 0) return;

        string? text = HoverText();
        if (text == null) return;

        _hoverTip.Show(text, this, _hoverPoint.X + 14, _hoverPoint.Y + 22);
        _hoverShown = true;
    }

    /// <summary>What to say about the cell or column under the pointer, or null if it no longer has anything to say.</summary>
    private string? HoverText()
    {
        if (_hoverCol >= _model.ColumnCount) return null;

        if (_hoverRow < 0) // a column header
        {
            int n = _model.GetFormulaCount(_hoverCol);
            if (_model.IsBacklinks(_hoverCol))
            {
                var (table, column) = _model.Columns[_hoverCol].Format!.BacklinkParts;
                return $"Rows of {table} whose {column} includes this row. Changing it changes theirs.";
            }
            if (_model.IsMutual(_hoverCol))
                return "The same from both ends: adding someone here adds this row to theirs.";
            if (_model.IsLink(_hoverCol))
                return $"Links to {(_model.IsMultiLink(_hoverCol) ? "rows of " : "a row of ")}{_model.Columns[_hoverCol].Format!.Format}, shown by Name.";
            if (_hoverCol == _model.NameColumn && _model.Columns[_hoverCol].Formula == null)
                return "Name (reserved): what a row of this table is called where other tables link to it.";
            if (_model.Columns[_hoverCol].Formula is { } columnFormula)
            {
                int differ = _model.CountExceptions(_hoverCol, null);
                return $"\u0192  Column formula:  {Shorten(columnFormula)}\n" + (differ == 0
                    ? "No cell differs from it."
                    : differ == 1 ? "1 cell differs from it." : $"{differ:N0} cells differ from it.");
            }
            if (n == 0) return null;
            return n == _model.RowCount
                ? $"\u0192  Every cell in this column is a formula ({n:N0})."
                : $"\u0192  {n:N0} of {_model.RowCount:N0} cells in this column are formulas.";
        }

        if (_hoverRow >= _model.RowCount) return null;
        if (_model.IsChips(_hoverCol) && !_model.IsFormula(_hoverRow, _hoverCol))
        {
            if (_model.IsBacklinks(_hoverCol) && _model.FindBacklinks(_hoverRow, _hoverCol).Problem is { } lost) return lost;
            var items = _model.LinkItems(_hoverRow, _hoverCol);
            if (items.Count == 0) return null;
            var lines = items.Take(12).Select(i => i.Problem == null ? i.Text : "Broken link. " + i.Problem).ToList();
            if (items.Count > lines.Count) lines.Add($"and {items.Count - lines.Count:N0} more");
            if (items.Any(i => i.Row >= 0)) lines.Add("Double-click a name to go to it.");
            return string.Join("\n", lines);
        }
        string? differs = _model.IsException(_hoverRow, _hoverCol)
            ? $"Differs from the column formula:  {Shorten(_model.Columns[_hoverCol].Formula!)}"
            : null;
        if (!_model.IsFormula(_hoverRow, _hoverCol)) return differs;

        string formula = Shorten(_model.GetEffectiveSource(_hoverRow, _hoverCol));
        string result = Shorten(_model.GetDisplay(_hoverRow, _hoverCol));
        string? error = _model.GetCellError(_hoverRow, _hoverCol);
        string tip = error == null
            ? $"Formula:  {formula}\nResult:    {result}"
            : $"Formula:  {formula}\n{result}  {error}";
        return differs == null ? tip : $"{tip}\n{differs}";
    }

    /// <summary>Keeps a tip to a sensible size: a few lines, a few hundred characters.</summary>
    private static string Shorten(string text)
    {
        const int maxLines = 6, maxChars = 400;
        string[] lines = text.Split('\n');
        if (lines.Length > maxLines) text = string.Join("\n", lines.Take(maxLines)) + "\n...";
        return text.Length > maxChars ? text.Substring(0, maxChars) + "..." : text;
    }

    private void OnBlinkTick(object? sender, EventArgs e)
    {
        _caretVisible = !_caretVisible;
        if (_editing && PositionOf(_curRow) >= 0 && _curCol < _colLeft.Length - 1)
            Invalidate(CellRect(_curRow, _curCol));
        CaretBlinked?.Invoke();
    }

    private void ResetBlink()
    {
        _caretVisible = true;
        _blink.Stop();
        if (_editing) _blink.Start();
    }

    // ════════════════════════════════════════════════════════════════════
    //  Editing internals
    // ════════════════════════════════════════════════════════════════════

    private int SelStart => Math.Min(_caret, _anchor);
    private int SelEnd => Math.Max(_caret, _anchor);
    private bool HasSelection => _caret != _anchor;

    private void BeginEdit(bool replace)
    {
        if (_editing || _model.RowCount == 0 || _model.ColumnCount == 0) return;

        ResetHover();
        if (PicksLink)
        {
            OpenPicker(string.Empty);
            return;
        }
        _text = replace ? string.Empty : _model.GetEffectiveSource(_curRow, _curCol); // a formula is edited as typed, not as its result
        _caret = _anchor = _text.Length;
        _editScroll = 0;
        _editTopLine = 0;
        _editLines = TextLines.CountLines(_text);

        int other = 1;
        for (int c = 0; c < _model.ColumnCount; c++)
            if (c != _curCol) other = Math.Max(other, TextLines.CountLines(_model.GetCell(_curRow, c)));
        _editOtherLines = other;
        _arrowsPick = replace;

        SetEditing(true);  // also re-fits the row height to the edit buffer
        AfterCaretMoved();
    }

    private void SetEditing(bool value)
    {
        if (_editing == value) return;
        _editing = value;
        _editingInBar = false;
        _dragSelecting = false;
        _picked = null;
        PickNote = null;
        ResetBlink();
        RefreshRowHeight(_curRow); // an auto-height row grows while editing and settles when done
        EditingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Link cells are chosen from a list; one that holds a formula is edited as text like any other.</summary>
    private bool PicksLink =>
        _curRow < _model.RowCount && _curCol < _model.ColumnCount && _model.IsChips(_curCol) &&
        !_model.IsFormula(_curRow, _curCol) && _model.ListedTable(_curCol) != null;

    private void OpenPicker(string typed)
    {
        var model = _model;
        int row = _curRow, col = _curCol;
        EnsureCellVisible(row, col);
        var choices = model.LinkChoices(col, row);
        var cell = CellRect(row, col);
        bool several = model.TakesSeveral(col);
        var picker = new LinkPicker(model.ListedTable(col)!.TableName, choices,
            model.LinkItems(row, col).Select(i => i.Id), several,
            model.CanAddLinked(col) ? name => AddLinkedRow(model, row, col, name) : null,
            typed, cell.Width);
        picker.Chosen += (id, wanted) =>
        {
            if (model != _model || row >= model.RowCount) return;
            var ids = several ? model.LinkItems(row, col).Select(i => i.Id).ToList() : new List<string>();
            ids.RemoveAll(i => string.Equals(i, id, StringComparison.OrdinalIgnoreCase));
            if (wanted && id.Length > 0) ids.Add(id);
            ApplyLinks(row, col, ids);
        };
        picker.MoveOn += () => SelectCell(row, col + 1);
        picker.Closed += (_, _) => BeginInvoke(() =>
        {
            picker.Dispose();
            Focus();
        });
        picker.Show(this, new Point(cell.Left, cell.Bottom));
    }

    /// <summary>
    /// Adds a row to the table that a link cell chooses from. The link to it is made next, and undone together with it.
    /// </summary>
    private string? AddLinkedRow(GridModel model, int row, int col, string name)
    {
        if (model != _model || model.ListedTable(col) is not { } table) return null;
        int at = table.UsedRowCount;
        bool appended = at == table.RowCount;
        var before = appended ? Array.Empty<string>()
            : Enumerable.Range(0, table.ColumnCount).Select(c => table.GetSource(at, c)).ToArray();
        if (model.AddLinkedRow(col, name) is not { } id) return null;

        var cells = Enumerable.Range(0, table.ColumnCount)
            .Select(c => new RemoteEdit(table, at, c, c < before.Length ? before[c] : string.Empty, table.GetSource(at, c)))
            .Where(e => e.Old != e.New).ToArray();
        Record(new Step(row, col, Array.Empty<CellEdit>(), null, Remote: cells, AppendedTo: appended ? table : null));
        _linkedRowAdded = true;
        return id;
    }

    private bool _linkedRowAdded; // the last step added a row that is about to be linked to

    /// <summary>Makes a link cell list these rows, as one undoable step even where that changes other rows.</summary>
    private void ApplyLinks(int row, int col, IReadOnlyList<string> ids)
    {
        bool chained = _linkedRowAdded;
        _linkedRowAdded = false;
        bool unused = _model.IsBlankRow(row);
        var done = new List<RemoteEdit>();
        foreach (var write in _model.PlanLinks(row, col, ids))
        {
            string old = write.Table.GetSource(write.Row, write.Column);
            write.Table.SetCell(write.Row, write.Column, write.Value);
            string now = write.Table.GetSource(write.Row, write.Column);
            if (now != old) done.Add(new RemoteEdit(write.Table, write.Row, write.Column, old, now));
        }
        if (unused && !_model.IsBlankRow(row))
            done.AddRange(_model.ApplyDefaults(row).Select(d => new RemoteEdit(_model, row, d.Column, string.Empty, d.Value)));
        if (done.Count == 0) return;

        Record(new Step(row, col, Array.Empty<CellEdit>(), null, Remote: done.ToArray(), Chained: chained));
        _looseRow = row;
        Invalidate();
    }

    /// <summary>Raised to show a row of another table (or this one).</summary>
    public event Action<string, int>? GoToRequested;

    /// <summary>Goes to a row that a link cell lists.</summary>
    internal void Follow(LinkItem item)
    {
        if (item.Table is { } table && item.Row >= 0) GoToRequested?.Invoke(table.TableName, item.Row);
    }

    // ── chips ───────────────────────────────────────────────────────────

    private const int ChipPad = 4, ChipGap = 3;

    /// <summary>Where the chips of a link cell go, on one line, and how many did not fit.</summary>
    private List<(Rectangle Box, LinkItem Item)> LayOutChips(List<LinkItem> items, Rectangle cell, out int hidden)
    {
        var chips = new List<(Rectangle, LinkItem)>();
        int x = cell.X + 3, right = cell.Right - 3;
        for (int i = 0; i < items.Count; i++)
        {
            int width = items[i].Text.Length * _charW + 2 * ChipPad;
            // Room is kept to say how many more there are.
            int reserve = i < items.Count - 1 ? 4 * _charW : 0;
            if (x + width > right - reserve)
            {
                if (i > 0) break;
                width = Math.Max(0, right - reserve - x);
            }
            chips.Add((new Rectangle(x, cell.Y + 2, width, Math.Min(_lineH, cell.Height - 3)), items[i]));
            x += width + ChipGap;
        }
        hidden = items.Count - chips.Count;
        return chips;
    }

    private void DrawChips(Graphics g, List<LinkItem> items, Rectangle cell, int limitRight)
    {
        var chips = LayOutChips(items, cell, out int hidden);
        using var back = new SolidBrush(Theme.ChipBack);
        using var brokenBack = new SolidBrush(Theme.BrokenLinkBack);
        foreach (var (box, item) in chips)
        {
            int width = Math.Min(box.Width, limitRight - box.X);
            if (width <= 0) return;
            bool broken = item.Problem != null;
            g.FillRectangle(broken ? brokenBack : back, box.X, box.Y, width, box.Height);
            TextRenderer.DrawText(g, item.Text, Font,
                new Rectangle(box.X + ChipPad, box.Y, Math.Max(0, width - 2 * ChipPad), box.Height),
                broken ? Theme.ErrorText : Theme.LinkText, TopEllipsis);
        }
        if (hidden == 0 || chips.Count == 0) return;
        int x = chips[^1].Box.Right + ChipGap;
        if (x + 2 * _charW < limitRight)
            TextRenderer.DrawText(g, "+" + hidden, Font, new Rectangle(x, cell.Y + 2, limitRight - x, _lineH),
                Theme.LinkText, TopClipped);
    }

    /// <summary>The chip under a point of the given cell, if any.</summary>
    private LinkItem? ChipAt(int row, int col, Point point)
    {
        if (!_model.IsChips(col)) return null;
        foreach (var (box, item) in LayOutChips(_model.LinkItems(row, col), CellRect(row, col), out _))
            if (box.Contains(point)) return item;
        return null;
    }

    /// <summary>Writes a value to the model and records it for undo.</summary>
    private void ApplyEdit(int row, int col, string text)
    {
        if (_model.IsBacklinks(col) || _model.IsMutual(col))
        {
            if (!FormulaSyntax.IsFormula(text)) ApplyLinks(row, col, _model.ParseLinks(col, text));
            return;
        }
        string old = _model.GetSource(row, col);
        if (old == text) return;

        // Typed or pasted into a date column, a local date is stored as ISO.
        if (_model.Columns[col].Format is { } format)
        {
            text = format.ToStored(text, System.Globalization.CultureInfo.CurrentCulture);
            if (old == text) return;
        }
        text = _model.ResolveLinkInput(col, text); // a name typed or pasted into a link column becomes its ID
        text = _model.NormalizeCell(row, col, text); // the column's own formula is stored as blank
        if (old == text) return;

        bool unused = _model.IsBlankRow(row);
        _model.SetCell(row, col, text);

        var changes = new List<CellEdit> { new(col, old, text) };
        if (unused && !_model.IsBlankRow(row))
            changes.AddRange(_model.ApplyDefaults(row).Select(d => new CellEdit(d.Column, string.Empty, d.Value)));
        Record(new Step(row, col, changes.ToArray(), null));
        _looseRow = row;
    }

    /// <summary>Gives up what the current cell holds of its own, so that it follows its column's formula again.</summary>
    public void UseColumnFormula()
    {
        CommitEdit();
        if (_curRow < _model.RowCount && _curCol < _model.ColumnCount && _model.IsException(_curRow, _curCol))
            ApplyEdit(_curRow, _curCol, string.Empty);
    }

    private void SetCaret(int index, bool extendSelection)
    {
        _caret = Math.Clamp(index, 0, _text.Length);
        if (!extendSelection) _anchor = _caret;
        AfterCaretMoved();
    }

    /// <summary>Replaces [start, end) of the edit buffer and puts the caret after the inserted text.</summary>
    private void ReplaceRange(int start, int end, string insert)
    {
        insert = Sanitize(insert);
        _text = _text.Substring(0, start) + insert + _text.Substring(end);
        _caret = _anchor = start + insert.Length;

        int lines = TextLines.CountLines(_text);
        if (lines != _editLines)
        {
            _editLines = lines;
            RefreshRowHeight(_curRow); // auto-height rows grow / shrink with the text
        }
        AfterCaretMoved();
    }

    private void AfterCaretMoved()
    {
        _desiredCol = _caret - LineStart(_caret);
        EnsureCaretVisible();
        if (!_picking) // which leaves the grid where it is: the user is looking at the cell picked
        {
            _picked = null;
            PickNote = null;
            EnsureCellVisible(_curRow, _curCol);
        }
        ResetBlink();
        Invalidate();
        if (_editing) EditTextChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── picking cells ───────────────────────────────────────────────────

    /// <summary>
    /// The part of the text that a pick replaces: the last pick, the selection, or nothing at the caret. Null if no name
    /// can go there; true if only a column's name can.
    /// </summary>
    private bool? PickPlace(out int start, out int end)
    {
        (start, end) = _picked is { } last ? (last.Start, last.End) : (SelStart, SelEnd);
        return _editing ? FormulaHelp.FindPick(_text, start, end) : null;
    }

    /// <summary>
    /// Writes what a cell (or a column, when <paramref name="row"/> is -1) is called into the formula being typed. False if
    /// nothing is being typed that could use it, so that a click there means what it usually does.
    /// </summary>
    private bool TryPick(int row, int col)
    {
        if (PickPlace(out int start, out int end) is not { } columnOnly) return false;

        var pick = _model.PickFor(_curRow, row, col, columnOnly);
        if (pick.Text != null)
        {
            // Kept apart from a word before it (AND, BY); the space stays when another cell is picked instead.
            if (FormulaSyntax.IsIdentifierPart(_text[start - 1]))
            {
                WriteText(start, start, " ");
                (start, end) = (start + 1, end + 1);
            }
            WriteText(start, end, pick.Text);
            _picked = new PickedCell(start, _caret, row, col);
        }
        PickNote = pick.Note;
        Invalidate();
        EditTextChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void WriteText(int start, int end, string text)
    {
        _picking = true;
        try { ReplaceRange(start, end, text); }
        finally { _picking = false; }
    }

    /// <summary>Picks the next cell in a direction, starting from the one being edited. Back there, the pick is taken out again.</summary>
    private void PickNeighbour(Keys key)
    {
        var (row, col) = _picked is { } last ? (last.Row < 0 ? _curRow : last.Row, last.Col) : (_curRow, _curCol);
        int position = PositionOf(row) + (key == Keys.Up ? -1 : key == Keys.Down ? 1 : 0);
        col += key == Keys.Left ? -1 : key == Keys.Right ? 1 : 0;
        if (position < 0 || position >= _model.View.Count || col < 0 || col >= _model.ColumnCount) return;

        row = RowShownAt(position);
        if (row != _curRow || col != _curCol) TryPick(row, col);
        else if (_picked is { } old) ReplaceRange(old.Start, old.End, string.Empty);
        EnsureCellVisible(row, col);
    }

    /// <summary>Outlines a cell that a formula refers to, or its whole column when the row is -1.</summary>
    private void DrawPicked(Graphics g, int row, int col, int gridBottom)
    {
        if (row >= 0 && PositionOf(row) < 0) return;
        var box = CellRect(row >= 0 ? row : _curRow, col);
        if (row < 0) box = new Rectangle(box.X, _headerH, box.Width, gridBottom - _headerH);
        using (var back = new SolidBrush(Color.FromArgb(24, AccentColor))) g.FillRectangle(back, box);
        using var border = new Pen(AccentColor, 2f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
        g.DrawRectangle(border, box.X + 1, box.Y + 1, box.Width - 3, box.Height - 3);
    }

    /// <summary>Scrolls the text inside the cell (whole characters / whole lines) so the caret stays visible.</summary>
    private void EnsureCaretVisible()
    {
        int position = PositionOf(_curRow);
        if (_curCol + 1 >= _colLeft.Length || position < 0 || position >= _rowCount) return;

        int cellW = _colLeft[_curCol + 1] - _colLeft[_curCol];
        int cellH = _rowTop[position + 1] - _rowTop[position];
        int capCols = Math.Max(1, (cellW - 1 - 2 * CellPad) / _charW);
        int capLines = Math.Max(1, (cellH - 1 - TopPad) / _lineH);

        int caretLine = LineIndexOf(_caret);
        int caretCol = _caret - LineStart(_caret);

        _editTopLine = Math.Clamp(_editTopLine, 0, Math.Max(0, TextLines.CountLines(_text) - capLines));
        if (caretLine < _editTopLine) _editTopLine = caretLine;
        else if (caretLine >= _editTopLine + capLines) _editTopLine = caretLine - capLines + 1;

        _editScroll = Math.Clamp(_editScroll, 0, Math.Max(0, TextLines.LongestLine(_text) - capCols));
        if (caretCol < _editScroll) _editScroll = caretCol;
        else if (caretCol > _editScroll + capCols) _editScroll = caretCol - capCols;
    }

    // ── helpers for the line structure of the edit buffer ───────────────

    /// <summary>Index of the first character of the line containing <paramref name="index"/>.</summary>
    private int LineStart(int index) => index == 0 ? 0 : _text.LastIndexOf('\n', index - 1) + 1;

    /// <summary>Index of the '\n' ending the line containing <paramref name="index"/> (or the text end).</summary>
    private int LineEnd(int index)
    {
        int i = _text.IndexOf('\n', index);
        return i < 0 ? _text.Length : i;
    }

    /// <summary>Zero-based line number of a character index.</summary>
    private int LineIndexOf(int index)
    {
        int n = 0;
        for (int i = 0; i < index; i++)
            if (_text[i] == '\n') n++;
        return n;
    }

    /// <summary>Index of the first character of a zero-based line.</summary>
    private int StartOfLine(int line)
    {
        int idx = 0;
        for (int i = 0; i < line; i++) idx = _text.IndexOf('\n', idx) + 1;
        return idx;
    }

    private static int CharClass(char c) =>
        char.IsWhiteSpace(c) ? 0 : (char.IsLetterOrDigit(c) || c == '_') ? 1 : 2;

    private int WordLeft(int i)
    {
        while (i > 0 && CharClass(_text[i - 1]) == 0) i--;
        if (i > 0)
        {
            int k = CharClass(_text[i - 1]);
            while (i > 0 && CharClass(_text[i - 1]) == k) i--;
        }
        return i;
    }

    private int WordRight(int i)
    {
        while (i < _text.Length && CharClass(_text[i]) == 0) i++;
        if (i < _text.Length)
        {
            int k = CharClass(_text[i]);
            while (i < _text.Length && CharClass(_text[i]) == k) i++;
        }
        return i;
    }

    // Line breaks are kept (as '\n'); tabs become spaces so the monospace maths stay valid.
    private static string Sanitize(string s) =>
        TextLines.NormalizeNewlines(s).Replace('\t', ' ');

    private static void SetClipboard(string text)
    {
        if (text.Length == 0) return; // Clipboard.SetText throws on empty strings
        PutOnClipboard(text.Replace("\n", "\r\n"));
    }

    private static void PutOnClipboard(string text)
    {
        try { Clipboard.SetText(text); }
        catch (ExternalException) { /* clipboard busy; ignore */ }
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    // What the last Ctrl+C / Ctrl+X copied, a cell or a block, and the clipboard's change counter right afterwards.
    private static string? _copiedSource;
    private static string[][]? _copiedBlock;
    private static uint _copiedSequence;

    /// <summary>
    /// Copies a cell. Other programs receive what the cell shows; pasting into a cell of this grid receives its
    /// source, so a formula copied to another row is still a formula (it refers to columns of its own row).
    /// </summary>
    private static void CopyCell(string display, string source)
    {
        if (source.Length == 0) source = display; // a list of linking rows has no source
        if (source.Length == 0) return; // nothing to copy from an empty cell
        SetClipboard(display.Length > 0 ? display : source);
        KeepCopy(source, null);
    }

    /// <summary>Copies a block in the same way: a table for other programs, the sources for this one.</summary>
    private static void CopyBlock(string display, string[][] sources)
    {
        if (display.Length == 0) return;
        PutOnClipboard(display);
        KeepCopy(null, sources);
    }

    private static void KeepCopy(string? source, string[][]? block)
    {
        (_copiedSource, _copiedBlock) = (source, block);
        _copiedSequence = GetClipboardSequenceNumber();
    }

    /// <summary>Text copied from inside a cell goes back into one cell, however many lines it has.</summary>
    private static void CopyText(string text)
    {
        if (text.Length == 0) return;
        SetClipboard(text);
        KeepCopy(text, null);
    }

    /// <summary>
    /// Ctrl+V. What was copied here goes in as it is. A block of cells (from elsewhere: tabs between cells, a line per row)
    /// is spread over the grid; a single one goes into every selected cell.
    /// </summary>
    private void Paste()
    {
        if (GetClipboardSequenceNumber() == _copiedSequence && (_copiedBlock != null || _copiedSource != null))
        {
            if (_copiedBlock != null) PasteBlock(_copiedBlock);
            else PasteCell(_copiedSource!);
            return;
        }
        string text = GetClipboard();
        if (text.Length == 0) return;

        var block = DelimitedText.Parse(text, '\t');
        if (block.Count > 1 || block[0].Length > 1)
        {
            PasteBlock(block);
            return;
        }
        // A spreadsheet quotes a single cell that holds line breaks; other quotes are part of the text.
        string cell = block[0][0].Contains('\n') ? block[0][0] : text;
        PasteCell(cell);
    }

    private void PasteCell(string text)
    {
        if (_hasBlock) PasteBlock(new[] { new[] { Sanitize(text) } });
        else ApplyEdit(_curRow, _curCol, Sanitize(text));
    }

    private static string GetClipboard()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText().TrimEnd('\r', '\n') : string.Empty; }
        catch (ExternalException) { return string.Empty; }
    }
}
