using System.ComponentModel;

namespace Columnwright;

// Several cells selected at once: a block of rows and columns next to each other, as shown, around the current cell.
// The current cell is the one that is typed into; the block is what copy, cut, clear, paste, fill and Delete Row work on.
// Its rows are places on the screen, so in a sorted or filtered table it never holds a row that can't be seen.
public sealed partial class GridEditor
{
    private readonly record struct Block(int Top, int Left, int Bottom, int Right)
    {
        public int Rows => Bottom - Top + 1;
        public int Columns => Right - Left + 1;
    }

    private enum BlockDrag { None, Cells, Rows }

    private bool _hasBlock;           // more than the current cell is selected
    private int _anchorPos, _anchorCol, _farPos, _farCol; // its corners: where it was begun, and the one that Shift moves
    private BlockDrag _blockDrag;
    private bool _blockDragMoved;     // far enough for it not to be a click
    private Point _blockPressed, _blockPoint;

    /// <summary>Cells were selected besides the current one, or are no longer.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>What is selected: the block, or the current cell alone.</summary>
    private Block Selected => _hasBlock
        ? new Block(Math.Min(_anchorPos, _farPos), Math.Min(_anchorCol, _farCol), Math.Max(_anchorPos, _farPos), Math.Max(_anchorCol, _farCol))
        : new Block(PositionOf(_curRow), _curCol, PositionOf(_curRow), _curCol);

    [Browsable(false)] internal bool HasBlock => _hasBlock;

    /// <summary>How many rows Delete Row would take out.</summary>
    [Browsable(false)] internal int SelectedRowCount => _model.RowCount == 0 ? 0 : Selected.Rows;

    /// <summary>The rows of the table and the columns that are selected.</summary>
    internal (int[] Rows, int Left, int Right) SelectedCells()
    {
        var block = Selected;
        return (RowsAt(block.Top, block.Bottom), block.Left, block.Right);
    }

    private int[] RowsAt(int top, int bottom) => Enumerable.Range(top, bottom - top + 1).Select(RowShownAt).ToArray();

    private bool InBlock(int position, int col) =>
        _hasBlock && Selected is var b && position >= b.Top && position <= b.Bottom && col >= b.Left && col <= b.Right;

    private bool SpansColumns(Block b) => b.Left == 0 && b.Right == _model.ColumnCount - 1;
    private bool SpansRows(Block b) => b.Top == 0 && b.Bottom == _model.View.Count - 1;

    /// <summary>Selects the cells between two corners. The current cell stays where it is.</summary>
    private void SelectBlock(int anchorPos, int anchorCol, int farPos, int farCol)
    {
        int lastPos = _model.View.Count - 1, lastCol = _model.ColumnCount - 1;
        if (lastPos < 0 || lastCol < 0) return;
        (anchorPos, farPos) = (Math.Clamp(anchorPos, 0, lastPos), Math.Clamp(farPos, 0, lastPos));
        (anchorCol, farCol) = (Math.Clamp(anchorCol, 0, lastCol), Math.Clamp(farCol, 0, lastCol));

        bool block = anchorPos != farPos || anchorCol != farCol;
        if (block == _hasBlock && (!block ||
            (anchorPos, anchorCol, farPos, farCol) == (_anchorPos, _anchorCol, _farPos, _farCol))) return;
        _hasBlock = block;
        (_anchorPos, _anchorCol, _farPos, _farCol) = (anchorPos, anchorCol, farPos, farCol);
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SelectAll()
    {
        CommitEdit();
        SelectBlock(0, 0, int.MaxValue, int.MaxValue);
    }

    /// <summary>Moves the far corner of the selection, as Shift with a key does, and shows it.</summary>
    private void Extend(int farPos, int farCol)
    {
        if (_hasBlock) SelectBlock(_anchorPos, _anchorCol, farPos, farCol);
        else SelectBlock(PositionOf(_curRow), _curCol, farPos, farCol);

        farPos = Math.Clamp(farPos, 0, _model.View.Count - 1);
        farCol = Math.Clamp(farCol, 0, _model.ColumnCount - 1);
        // Whole rows and columns reach out of sight as a matter of course, so that is no reason to scroll.
        var b = Selected;
        EnsureCellVisible(RowShownAt(farPos), farCol, sideways: !SpansColumns(b) || b.Columns == 1, upright: !SpansRows(b) || b.Rows == 1);
    }

    private bool HandleSelectionKey(KeyEventArgs e, int page)
    {
        if (e.Alt) return false;
        var b = Selected;
        int lastPos = _model.View.Count - 1, lastCol = _model.ColumnCount - 1;
        if (e.Control && !e.Shift)
            switch (e.KeyCode)
            {
                case Keys.A: SelectAll(); return true;
                case Keys.Space: SelectBlock(0, b.Left, lastPos, b.Right); return true;
                case Keys.D: FillFromAbove(); return true;
            }
        if (!e.Shift) return false;

        var (pos, col) = _hasBlock ? (_farPos, _farCol) : (b.Top, b.Left);
        switch (e.KeyCode)
        {
            case Keys.Space when !e.Control: SelectBlock(b.Top, 0, b.Bottom, lastCol); return true;
            case Keys.Left: Extend(pos, col - 1); return true;
            case Keys.Right: Extend(pos, col + 1); return true;
            case Keys.Up: Extend(pos - 1, col); return true;
            case Keys.Down: Extend(pos + 1, col); return true;
            case Keys.PageUp: Extend(pos - page, col); return true;
            case Keys.PageDown: Extend(pos + page, col); return true;
            case Keys.Home: Extend(e.Control ? 0 : pos, 0); return true;
            case Keys.End: Extend(e.Control ? lastPos : pos, lastCol); return true;
        }
        return false;
    }

    /// <summary>
    /// Enter and Tab go round the cells of a block, down or across, so that it can be filled in without leaving it. False
    /// if there is none.
    /// </summary>
    private bool StepInBlock(int direction, bool across)
    {
        if (!InBlock(PositionOf(_curRow), _curCol)) return false;
        var b = Selected;
        int down = PositionOf(_curRow) - b.Top, right = _curCol - b.Left, cells = b.Rows * b.Columns;
        int next = ((across ? down * b.Columns + right : right * b.Rows + down) + direction + cells) % cells;
        (down, right) = across ? (next / b.Columns, next % b.Columns) : (next % b.Rows, next / b.Rows);
        MoveTo(RowShownAt(b.Top + down), b.Left + right, keepBlock: true);
        return true;
    }

    // ── with the mouse ──────────────────────────────────────────────────

    private static bool ShiftDown => (ModifierKeys & Keys.Shift) == Keys.Shift;

    /// <summary>A row's number was pressed: selects the row, or with Shift the rows up to it.</summary>
    private void PressRow(int row, Point at, bool shift)
    {
        CommitEdit();
        if (!shift) MoveTo(row, _curCol, sideways: false); // it may put a changed row in its place, moving this one
        SelectBlock(PositionOf(_curRow), 0, PositionOf(shift ? row : _curRow), int.MaxValue);
        BeginBlockDrag(BlockDrag.Rows, at);
    }

    /// <summary>The cell was pressed with Shift down: selects the cells from the current one up to it.</summary>
    private void PressFarCell(int row, int col, Point at)
    {
        CommitEdit();
        SelectBlock(PositionOf(_curRow), _curCol, PositionOf(row), col);
        BeginBlockDrag(BlockDrag.Cells, at);
    }

    private void BeginBlockDrag(BlockDrag kind, Point at)
    {
        _blockDrag = kind;
        _blockDragMoved = false;
        _blockPressed = _blockPoint = at;
    }

    private void EndBlockDrag()
    {
        if (_blockDrag == BlockDrag.None) return;
        _blockDrag = BlockDrag.None;
        _dragScroll.Stop();
    }

    private void DragBlockTo(Point p)
    {
        // Pressing a cell can scroll the grid or move its row, so that the pointer is over another one without having moved.
        if (!_blockDragMoved && Math.Abs(p.X - _blockPressed.X) <= SystemInformation.DragSize.Width &&
            Math.Abs(p.Y - _blockPressed.Y) <= SystemInformation.DragSize.Height) return;
        _blockDragMoved = true;
        _blockPoint = p;
        UpdateBlockDrag();
        _dragScroll.Enabled = BlockScroll() != Point.Empty;
    }

    private void UpdateBlockDrag()
    {
        if (_model.View.Count == 0 || _colLeft.Length < 2) return;
        int row = PositionOf(_curRow), pos = PositionAtPointer(_blockPoint);
        if (_blockDrag == BlockDrag.Rows)
        {
            SelectBlock(row, 0, pos, int.MaxValue);
            return;
        }
        int x = Math.Clamp(_blockPoint.X, _rowHeaderW, _rowHeaderW + Math.Max(0, _viewW - 1)) - _rowHeaderW + ScrollX;
        SelectBlock(row, _curCol, pos, x >= _contentW ? int.MaxValue : ColumnAt(x));
    }

    /// <summary>Which way to scroll while the pointer is held outside the cells.</summary>
    private Point BlockScroll() => new(
        _blockDrag == BlockDrag.Rows ? 0 : _blockPoint.X < _rowHeaderW ? -4 * _charW : _blockPoint.X >= _rowHeaderW + _viewW ? 4 * _charW : 0,
        _blockPoint.Y < _headerH ? -_rowH : _blockPoint.Y >= _headerH + _viewH ? _rowH : 0);

    /// <summary>The place of the row level with the pointer; the nearest one shown, if it is above or below the cells.</summary>
    private int PositionAtPointer(Point p)
    {
        int y = Math.Clamp(p.Y, _headerH, _headerH + Math.Max(0, _viewH - 1)) - _headerH + ScrollY;
        return y >= _contentH ? _rowCount - 1 : RowAt(y);
    }

    private void OnDragScrollTick(object? sender, EventArgs e)
    {
        if (_filling)
        {
            ScrollBy(0, _fillPoint.Y < _headerH ? -_rowH : _rowH);
            UpdateFillRow();
        }
        else if (_blockDrag != BlockDrag.None)
        {
            var by = BlockScroll();
            ScrollBy(by.X, by.Y);
            UpdateBlockDrag();
        }
        else _dragScroll.Stop();
    }

    // ── what is done to the selection ───────────────────────────────────

    /// <summary>Records a change to a block of cells that has been made, selected again when it is undone or redone.</summary>
    private void RecordBlock(List<CellChange> changes, Block block) =>
        Record(new Step(RowShownAt(block.Top), block.Left, Array.Empty<CellEdit>(), null, Pasted: changes.ToArray(), Area: AreaOf(block)));

    private (int Row, int Col, int Rows)? AreaOf(Block block) => (RowShownAt(block.Bottom), block.Right, block.Rows);

    /// <summary>Selects the block that a step changed, if its rows are still shown next to each other.</summary>
    private void SelectArea(Step step)
    {
        if (step.Area is not { } area || step.Col >= _model.ColumnCount) return;
        int top = PositionOf(step.Row), bottom = PositionOf(area.Row);
        if (top >= 0 && bottom - top == area.Rows - 1) SelectBlock(top, step.Col, bottom, area.Col);
    }

    private void ClearSelected()
    {
        if (!_hasBlock)
        {
            if (_model.FollowsColumnFormula(_curRow, _curCol))
                Notice?.Invoke("This cell follows its column's formula. To change that, right-click > Column Settings.");
            else
                ApplyEdit(_curRow, _curCol, string.Empty);
            return;
        }
        var (rows, left, right) = SelectedCells();
        var changes = _model.ClearCells(rows, left, right);
        if (changes.Count > 0) RecordBlock(changes, Selected);
        else if (rows.Any(r => Enumerable.Range(left, right - left + 1).Any(c => _model.FollowsColumnFormula(r, c))))
            Notice?.Invoke("These cells follow their column's formula. To change that, right-click > Column Settings.");
        else if (left == right && left == _model.IdColumn) Notice?.Invoke("IDs stay, because other rows may link to them.");
    }

    private void CopySelected()
    {
        if (!_hasBlock)
        {
            CopyCell(_model.CopiedText(_curRow, _curCol), _model.CopiedSource(_curRow, _curCol));
            return;
        }
        var (rows, left, right) = SelectedCells();
        if (SpansRows(Selected)) // of a whole column, the unused rows at the end mean nothing
        {
            int used = rows.Length;
            while (used > 1 && _model.IsBlankRow(rows[used - 1])) used--;
            rows = rows[..used];
        }
        string[][] Cells(Func<int, int, string> cell) =>
            rows.Select(r => Enumerable.Range(left, right - left + 1).Select(c => cell(r, c)).ToArray()).ToArray();
        CopyBlock(DelimitedText.Write(Cells(_model.CopiedText), '\t'), Cells(_model.CopiedSource));
    }

    /// <summary>Puts one value in every selected cell, or repeats a block that goes into the selection a whole number of times.</summary>
    private IReadOnlyList<string[]> FitSelection(IReadOnlyList<string[]> block)
    {
        if (!_hasBlock) return block;
        var b = Selected;
        int rows = block.Count, columns = block.Max(r => r.Length);
        if (rows == b.Rows && columns == b.Columns || b.Rows % rows != 0 || b.Columns % columns != 0) return block;
        return Enumerable.Range(0, b.Rows).Select(r => Enumerable.Range(0, b.Columns)
            .Select(c => block[r % rows].ElementAtOrDefault(c % columns) ?? string.Empty).ToArray()).ToArray();
    }

    /// <summary>
    /// Copies the selected cells into those of their columns up or down to <paramref name="toRow"/>, over and over if there
    /// are more, as one undoable step.
    /// </summary>
    public void FillTo(int toRow) => Fill(PositionOf(toRow), blanksOnly: false);

    /// <summary>Fills the blank cells below the selection, down to the last row that holds anything.</summary>
    public void FillBlanksDown()
    {
        int position = _model.View.Count - 1;
        while (position >= 0 && _model.IsBlankRow(RowShownAt(position))) position--;
        if (position > Selected.Bottom) Fill(position, blanksOnly: true); // otherwise there is nothing below to fill
    }

    private void Fill(int to, bool blanksOnly)
    {
        CommitEdit();
        var b = Selected;
        if (b.Top < 0 || to < 0 || _curCol >= _model.ColumnCount || (to >= b.Top && to <= b.Bottom)) return;

        bool down = to > b.Bottom;
        var source = RowsAt(b.Top, b.Bottom);
        var through = down ? RowsAt(b.Bottom + 1, to) : RowsAt(to, b.Top - 1);
        if (!down) // the row next to the selection gets its first one from the bottom
        {
            Array.Reverse(source);
            Array.Reverse(through);
        }
        FillRows(source, through, b, blanksOnly);
        SelectBlock(down ? b.Top : b.Bottom, b.Left, to, b.Right);
    }

    /// <summary>Ctrl+D: the first selected row goes into the others, or the cell above into the current one.</summary>
    private void FillFromAbove()
    {
        var b = Selected;
        if (b.Rows == 1 && b.Top == 0) return;
        if (b.Rows == 1) FillRows(RowsAt(b.Top - 1, b.Top - 1), RowsAt(b.Top, b.Top), b, blanksOnly: false);
        else FillRows(RowsAt(b.Top, b.Top), RowsAt(b.Top + 1, b.Bottom), b, blanksOnly: false);
    }

    /// <summary>Puts text in the current cell, as if it had been typed.</summary>
    internal void SetCurrentCell(string text)
    {
        CommitEdit();
        if (_curRow < _model.RowCount && _curCol < _model.ColumnCount) ApplyEdit(_curRow, _curCol, text);
    }

    /// <summary>Replaces text in the cells at these places, as one undoable step. Returns how many changed.</summary>
    internal int ReplaceIn(IEnumerable<long> places, string what, string with)
    {
        CommitEdit();
        var changes = _model.ReplaceIn(places, what, with);
        if (changes.Count == 0) return 0;
        Record(new Step(changes[0].Row, changes[0].Column, Array.Empty<CellEdit>(), null, Pasted: changes.ToArray()));
        ArrangeRows(withLastStep: true);
        CurrentCellChanged?.Invoke(this, EventArgs.Empty);
        return changes.Count;
    }

    private void FillRows(int[] source, int[] through, Block selected, bool blanksOnly)
    {
        var changes = _model.FillCells(source, through, selected.Left, selected.Right, blanksOnly);
        if (changes.Count > 0) RecordBlock(changes, selected);
    }
}
