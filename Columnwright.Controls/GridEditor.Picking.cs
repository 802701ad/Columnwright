namespace Columnwright;

// Clicking on a cell, or going to it with the arrow keys, to put its name into the formula being typed.
public partial class GridEditor
{
    // ── picking cells ───────────────────────────────────────────────────

    /// <summary>
    /// The part of the text that a pick replaces: the last pick, the selection, or nothing at the caret. Null if no name
    /// can go there; true if only a column's name can.
    /// </summary>
    private bool? PickPlace(out int start, out int end)
    {
        (start, end) = _picked is { } last ? (last.Start, last.End) : (_edit.SelectionStart, _edit.SelectionEnd);
        return _editing ? _source.FindPick(_edit.Text, start, end) : null;
    }

    /// <summary>
    /// Writes what a cell (or a column, when <paramref name="row"/> is -1) is called into the formula being typed. False if
    /// nothing is being typed that could use it, so that a click there means what it usually does.
    /// </summary>
    private bool TryPick(int row, int col)
    {
        if (PickPlace(out int start, out int end) is not { } columnOnly) return false;

        var pick = _source.Pick(_curRow, row, col, columnOnly);
        if (pick.Text != null)
        {
            // Kept apart from a word before it (AND, BY); the space stays when another cell is picked instead.
            if (start > 0 && _source.NeedsSpaceAfter(_edit.Text[start - 1]))
            {
                WriteText(start, start, " ");
                (start, end) = (start + 1, end + 1);
            }
            WriteText(start, end, pick.Text);
            _picked = new PickedCell(start, _edit.Caret, row, col);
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
        if (position < 0 || position >= _source.ShownCount || col < 0 || col >= _source.ColumnCount) return;

        row = RowShownAt(position);
        if (row != _curRow || col != _curCol) TryPick(row, col);
        else if (_picked is { } old) ReplaceRange(old.Start, old.End, string.Empty);
        EnsureCellVisible(row, col);
    }

    /// <summary>Outlines a cell that another gets its value from, or its whole column when the row is -1.</summary>
    private void DrawPicked(Graphics g, int row, int col, int gridBottom)
    {
        if (row >= 0 && PositionOf(row) < 0) return;
        var box = CellRect(row >= 0 ? row : _curRow, col);
        if (row < 0) box = new Rectangle(box.X, _headerH, box.Width, gridBottom - _headerH);
        using (var back = new SolidBrush(Color.FromArgb(24, _style.Accent))) g.FillRectangle(back, box);
        using var border = new Pen(_style.Accent, 2f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
        g.DrawRectangle(border, box.X + 1, box.Y + 1, box.Width - 3, box.Height - 3);
    }
}
