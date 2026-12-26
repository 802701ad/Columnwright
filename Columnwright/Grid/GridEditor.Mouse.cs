namespace Columnwright;

// What the mouse does: selecting, editing, resizing, filling and following links.
public sealed partial class GridEditor
{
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
                _resizeStartSize = ColumnWidthPx(_model.GetColumnWidth(border));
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
            // Only when it comes to another width: pressing the button on a border is not choosing one.
            int characters = CharactersIn(_resizeStartSize + e.X - _resizeStartPos);
            if (characters != _model.GetColumnWidth(_resizeIndex)) _model.SetColumnWidth(_resizeIndex, characters);
            return;
        }
        if (_resizeKind == ResizeKind.Row)
        {
            int lines = LinesIn(_resizeStartSize + e.Y - _resizeStartPos);
            if (lines != LinesIn(RowHeightPx(_resizeIndex))) _model.SetRowHeight(_resizeIndex, lines);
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
        int column = _editScroll + FloorDiv(p.X - (cell.X + CellPad) + _charW / 2, _charW);
        return _edit.IndexAt(line, column);
    }

    private static int FloorDiv(int a, int b)
    {
        int q = a / b;
        if (a % b != 0 && (a < 0) != (b < 0)) q--;
        return q;
    }
}
