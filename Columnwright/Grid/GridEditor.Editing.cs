namespace Columnwright;

// Editing a cell: beginning, keeping up with the text and caret (which are in Model/EditBuffer.cs), and writing the
// result to the model.
public sealed partial class GridEditor
{
    private void BeginEdit(bool replace)
    {
        if (_editing || _model.RowCount == 0 || _model.ColumnCount == 0) return;

        ResetHover();
        if (PicksLink)
        {
            OpenPicker(string.Empty);
            return;
        }
        _edit.Start(replace ? string.Empty : _model.GetEffectiveSource(_curRow, _curCol)); // a formula is edited as typed, not as its result
        _editScroll = 0;
        _editTopLine = 0;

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
