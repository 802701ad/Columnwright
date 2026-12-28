using System.ComponentModel;

namespace Columnwright;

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

public partial class GridEditor : Control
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

    /// <summary>The colour of selected text, for whatever else shows the same edit.</summary>
    public static Color SelectionColor => GridStyle.Default.Selection;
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
    private GridSource _source = new MemoryGridSource();
    private GridStyle _style = GridStyle.Default;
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
    private readonly EditBuffer _edit = new(); // the text being edited, its caret and selection
    private int _editScroll;             // first visible character column while editing
    private int _editTopLine;            // first visible line while editing (fixed-height rows)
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

    /// <summary>Something the user should be told about what was just done.</summary>
    public event Action<string>? Notice;

    /// <summary>A row was inserted or deleted, directly or by undo / redo. (Cell changes are reported by the source.)</summary>
    public event EventHandler? RowsChanged;

    /// <summary>Shift+F2: the user wants to edit the current row as text.</summary>
    public event EventHandler? EditRowRequested;

    /// <summary>Asks for the current cell, or the edit in progress, to be shown in a window of its own.</summary>
    public event Action? EditInWindowRequested;

    public GridEditor()
    {
        SetStyle(ControlStyles.UserPaint
               | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw
               | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Color.White;
        ForeColor = _style.Text;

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

        Listen(_source);
        // The editing maths assume a monospace font: caret x = column * _charW.
        Font = GridStyle.CreateMonoFont();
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

    /// <summary>The data shown and edited.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public GridSource Source
    {
        get => _source;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(value, _source)) return;

            LeaveData();
            Unlisten(_source);
            _source = value;
            Listen(value);
            ShowData();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public GridStyle Style
    {
        get => _style;
        set
        {
            _style = value ?? GridStyle.Default;
            ForeColor = _style.Text;
            Invalidate();
        }
    }

    private void Listen(GridSource source)
    {
        source.CellChanged += Source_CellChanged;
        source.StructureChanged += Source_StructureChanged;
        source.Replacing += LeaveData;
        source.Replaced += ShowData;
        source.Rearranging += DropBlock;
    }

    private void Unlisten(GridSource source)
    {
        source.CellChanged -= Source_CellChanged;
        source.StructureChanged -= Source_StructureChanged;
        source.Replacing -= LeaveData;
        source.Replaced -= ShowData;
        source.Rearranging -= DropBlock;
    }

    /// <summary>Finishes with the data shown, before other data takes its place.</summary>
    private void LeaveData()
    {
        CancelEdit();
        CancelFill();
        EndBlockDrag();
        SettleRow();
        _hasBlock = false;
    }

    private void ShowData()
    {
        _curCol = 0;
        _curRow = _source.IsViewActive ? _source.RowShownAt(0) : 0;
        _vBar.Value = 0;
        _hBar.Value = 0;

        RecalcAll();
        Invalidate();
        OnCurrentCellChanged();
    }

    private void DropBlock() => _hasBlock = false; // the rows may be anywhere now

    protected void OnCurrentCellChanged() => CurrentCellChanged?.Invoke(this, EventArgs.Empty);
    [Browsable(false)] public int CurrentRow => _curRow;
    [Browsable(false)] public int CurrentColumn => _curCol;
    [Browsable(false)] public bool IsEditing => _editing;

    /// <summary>The text being edited; meaningful while <see cref="IsEditing"/>.</summary>
    [Browsable(false)] public string EditText => _edit.Text;

    /// <summary>The caret position in <see cref="EditText"/>.</summary>
    [Browsable(false)] public int EditCaret => _edit.Caret;

    /// <summary>What the cell just picked means in the formula, or why it can't be used; null at any other time.</summary>
    [Browsable(false)] public string? PickNote { get; private set; }

    /// <summary>True when a click on a cell would put its name into the formula being typed.</summary>
    [Browsable(false)] public bool CanPick => PickPlace(out _, out _) != null;

    private string _highlighted = string.Empty;

    /// <summary>Text that Find is looking for: cells that show it are marked. Blank for none.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Highlighted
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
        if (_source.RowCount == 0 || _source.ColumnCount == 0) return;

        row = Math.Clamp(row, 0, _source.RowCount - 1);
        col = Math.Clamp(col, 0, _source.ColumnCount - 1);
        var moved = row != _source.ChangedRow ? SettleRow() : null;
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
        if (moved is { } to && !_source.IsSorted) // last, so that nothing overwrites it
            Notice?.Invoke(to.Notice);
    }

    /// <summary>True while a changed row may still be out of its place, because the user is on it.</summary>
    [Browsable(false)] public bool HasLooseRow => _source.ChangedRow >= 0;

    /// <summary>
    /// Puts the row that was being changed in its place, if the source keeps its rows in an order. Returns where it went,
    /// or null if it is there already.
    /// </summary>
    public GridMove? SettleRow()
    {
        var moved = _source.Settle(_curCol);
        if (moved is { } move) _curRow = PlaceAfter(_curRow, move.From, move.To);
        return moved;
    }
    /// <summary>The number a row has after another has moved.</summary>
    private static int PlaceAfter(int row, int from, int to)
    {
        if (row == from) return to;
        if (row > from) row--;
        return row >= to ? row + 1 : row;
    }

    /// <summary>
    /// Follows the source after it has put all its rows in order: <paramref name="currentRow"/> is the number the current
    /// row has now, or null if nothing moved.
    /// </summary>
    protected bool ShowArranged(int? currentRow)
    {
        if (currentRow is not { } now) return false;
        _curRow = now;
        if (_source.RowCount > 0 && _source.ColumnCount > 0) EnsureCellVisible(_curRow, _curCol);
        OnCurrentCellChanged();
        return true;
    }
    /// <summary>
    /// Selects a column (and ensures it is visible horizontally), even if the table has 0 rows. With
    /// <paramref name="toRow"/>, the current row is scrolled into view as well.
    /// </summary>
    public void SelectColumn(int col, bool toRow = true)
    {
        CommitEdit();
        if (_source.ColumnCount == 0) return;

        col = Math.Clamp(col, 0, _source.ColumnCount - 1);
        int row = _source.RowCount > 0 ? Math.Clamp(_curRow, 0, _source.RowCount - 1) : 0;
        bool changed = row != _curRow || col != _curCol || _hasBlock;
        _curRow = row;
        _curCol = col;
        _hasBlock = false;

        if (_source.RowCount > 0 && toRow)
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
    /// Makes a change that sorts or filters what is shown. The current cell goes along with its row if that is still
    /// there, or, with <paramref name="stay"/>, remains where it is on the screen, so that nothing scrolls.
    /// </summary>
    public void ChangeShown(Action change, bool stay = false)
    {
        CommitEdit();
        CancelFill();
        SettleRow();
        _hasBlock = false; // its rows won't be next to each other
        int position = PositionOf(_curRow);
        change();
        if (stay && position >= 0 && _source.ShownCount > 0) _curRow = RowShownAt(Math.Min(position, _source.ShownCount - 1));
        else KeepCurrentRowShown();
        RecalcRows(0);
        UpdateScrollBars();
        if (!stay) EnsureCellVisible(_curRow, _curCol);
        Invalidate();
        OnCurrentCellChanged();
    }
    // Positions on screen and rows of the data differ while it is sorted or filtered.
    private int PositionOf(int row) => _source.PositionOf(row);
    private int RowShownAt(int position) => _source.RowShownAt(position);
    /// <summary>The row a number of places above or below the current one, as shown.</summary>
    private int RowFromCurrent(int places) =>
        _source.ShownCount == 0 ? 0 : RowShownAt(Math.Clamp(PositionOf(_curRow) + places, 0, _source.ShownCount - 1));

    /// <summary>Lays the rows out again once the order they are shown in has changed without the source saying so.</summary>
    private void LayOutPlacedRow()
    {
        if (!_source.IsViewActive) return;
        RecalcRows(0);
        UpdateScrollBars();
    }
    private void Reveal(int row)
    {
        if (PositionOf(row) >= 0) return;
        _source.Reveal(row);
        RecalcRows(0);
        UpdateScrollBars();
    }

    private void KeepCurrentRowShown()
    {
        if (_source.RowCount > 0 && PositionOf(_curRow) < 0) _curRow = RowShownAt(0);
    }

    public void CommitEdit()
    {
        CommitRename();
        if (!_editing) return;
        _source.Write(_curRow, _curCol, _edit.Text);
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

    /// <summary>Deletes the selected rows.</summary>
    public void DeleteRows()
    {
        CommitEdit();
        if (_source.RowCount == 0 || _source.ColumnCount == 0 || !_source.CanDeleteRows) return;

        var block = Selected;
        int position = block.Top;
        var rows = RowsAt(block.Top, block.Bottom);
        if (_source.DeleteWarning(rows) is { } warning && MessageBox.Show(this, warning.Text, warning.Title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        if (!_source.DeleteRows(rows, _curCol)) return;

        RowsChanged?.Invoke(this, EventArgs.Empty);
        SelectCell(RowShownAt(Math.Min(position, _source.ShownCount - 1)), _curCol);
        OnCurrentCellChanged(); // the same position now holds another row
    }

    /// <summary>
    /// Inserts a row before <paramref name="index"/> and selects it. Without <paramref name="values"/> the source says
    /// what it starts with.
    /// </summary>
    public void InsertRow(int index, string[]? values = null, int? column = null)
    {
        CommitEdit();
        if (!_source.CanInsertRows) return;
        if (_source.ChangedRow >= 0) // above or below this row means where it belongs
        {
            int offset = index - _curRow;
            SettleRow();
            if (offset is 0 or 1) index = _curRow + offset;
        }

        int col = column ?? _curCol;
        index = _source.InsertRow(index, _curRow, col, values);
        LayOutPlacedRow();

        RowsChanged?.Invoke(this, EventArgs.Empty);
        SelectCell(index, col);
        _source.MarkChanged(index);
        OnCurrentCellChanged(); // the same position now holds another row
    }

    /// <summary>Replaces a whole row.</summary>
    /// <returns>True if that changed anything.</returns>
    public bool SetRow(int row, IReadOnlyList<string> values)
    {
        CommitEdit();
        return _source.SetRow(row, values, _curCol);
    }

    /// <summary>Inserts a row above the selected ones, or below them.</summary>
    public void InsertRowBeside(bool above)
    {
        CommitEdit();
        if (_hasBlock) SelectCell(RowShownAt(above ? Selected.Top : Selected.Bottom), _curCol);
        InsertRow(_source.RowCount == 0 || above ? _curRow : _curRow + 1);
    }

    /// <summary>Sizes a column to what it holds.</summary>
    public void AutoFitColumn(int column)
    {
        if (column < 0 || column >= _source.ColumnCount) return;
        _source.FitColumn(column);
    }

    /// <summary>Clears a row's fixed height so it fits its text again.</summary>
    public void AutoFitRow(int row)
    {
        if (row < 0 || row >= _source.RowCount) return;
        _source.SetRowHeight(row, 0);
    }

    // ════════════════════════════════════════════════════════════════════
    //  Source notifications
    // ════════════════════════════════════════════════════════════════════

    private void Source_StructureChanged(object? sender, GridStructureChangedEventArgs e)
    {
        if (e.ColumnSchemaChanged)
        {
            CancelEdit();
            CancelFill();
        }

        // A block is made of places on the screen, so it holds as long as there are as many.
        bool let = _hasBlock && (e.ColumnSchemaChanged || _rowCount != _source.ShownCount);
        if (let) _hasBlock = false;
        if (e.ColumnsChanged) RecalcColumns();
        // Sorted or filtered, a row of the data says nothing about which positions moved.
        if (e.FirstChangedRow != int.MaxValue || _rowCount != _source.ShownCount)
            RecalcRows(_source.IsViewActive ? 0 : Math.Min(e.FirstChangedRow, _rowCount));

        int prevRow = _curRow, prevCol = _curCol;
        if (_source.ColumnCount == 0)
        {
            _curRow = 0;
            _curCol = 0;
        }
        else
        {
            _curRow = _source.RowCount > 0 ? Math.Clamp(_curRow, 0, _source.RowCount - 1) : 0;
            _curCol = Math.Clamp(_curCol, 0, _source.ColumnCount - 1);
            KeepCurrentRowShown();
        }

        UpdateScrollBars();
        if (_editing) EnsureCaretVisible();
        Invalidate();

        if (prevRow != _curRow || prevCol != _curCol || e.ColumnsChanged || let)
            OnCurrentCellChanged();
    }

    private void Source_CellChanged(int row)
    {
        RefreshRowHeight(row); // the text may have gained or lost lines
        Invalidate();
    }
}