namespace Columnwright;

// Editing a cell: beginning, keeping up with the text and caret (which are in EditBuffer.cs), and writing the
// result to the source.
public partial class GridEditor
{
    private void BeginEdit(bool replace)
    {
        if (_editing || _source.RowCount == 0 || _source.ColumnCount == 0) return;

        ResetHover();
        if (PicksFromList)
        {
            OpenPicker(string.Empty);
            return;
        }
        _edit.Start(replace ? string.Empty : _source.GetEditText(_curRow, _curCol)); // a formula is edited as typed, not as its result
        _editScroll = 0;
        _editTopLine = 0;

        int other = 1;
        for (int c = 0; c < _source.ColumnCount; c++)
            if (c != _curCol) other = Math.Max(other, TextLines.CountLines(_source.GetText(_curRow, c)));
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

    /// <summary>Puts text in the current cell, as if it had been typed.</summary>
    public void SetCurrentCell(string text)
    {
        CommitEdit();
        if (_curRow < _source.RowCount && _curCol < _source.ColumnCount) _source.Write(_curRow, _curCol, text);
    }
    private void SetCaret(int index, bool extendSelection)
    {
        _edit.MoveTo(index, extendSelection);
        AfterCaretMoved();
    }

    /// <summary>Types or pastes text over the selection.</summary>
    private void Insert(string text) => ReplaceRange(_edit.SelectionStart, _edit.SelectionEnd, text);

    /// <summary>Replaces [start, end) of the edited text and puts the caret after the inserted text.</summary>
    private void ReplaceRange(int start, int end, string insert) => ChangeText(edit =>
    {
        edit.Replace(start, end, insert);
        return true;
    });

    /// <summary>Changes the edited text, and catches up with it unless the change says there was nothing to do.</summary>
    private void ChangeText(Func<EditBuffer, bool> change)
    {
        int lines = _edit.LineCount;
        if (!change(_edit)) return;
        if (_edit.LineCount != lines) RefreshRowHeight(_curRow); // auto-height rows grow / shrink with the text
        AfterCaretMoved();
    }

    /// <summary>To be called after every change of the text, caret or selection.</summary>
    private void AfterCaretMoved()
    {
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

    /// <summary>Scrolls the text inside the cell (whole characters / whole lines) so the caret stays visible.</summary>
    private void EnsureCaretVisible()
    {
        int position = PositionOf(_curRow);
        if (_curCol + 1 >= _colLeft.Length || position < 0 || position >= _rowCount) return;

        int cellW = _colLeft[_curCol + 1] - _colLeft[_curCol];
        int cellH = _rowTop[position + 1] - _rowTop[position];
        int capCols = Math.Max(1, (cellW - 1 - 2 * CellPad) / _charW);
        int capLines = Math.Max(1, (cellH - 1 - TopPad) / _lineH);

        int caretLine = _edit.CaretLine;
        int caretCol = _edit.CaretColumn;

        _editTopLine = Math.Clamp(_editTopLine, 0, Math.Max(0, _edit.LineCount - capLines));
        if (caretLine < _editTopLine) _editTopLine = caretLine;
        else if (caretLine >= _editTopLine + capLines) _editTopLine = caretLine - capLines + 1;

        _editScroll = Math.Clamp(_editScroll, 0, Math.Max(0, TextLines.LongestLine(_edit.Text) - capCols));
        if (caretCol < _editScroll) _editScroll = caretCol;
        else if (caretCol > _editScroll + capCols) _editScroll = caretCol - capCols;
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
}
