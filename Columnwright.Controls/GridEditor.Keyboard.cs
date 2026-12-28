namespace Columnwright;

// What the keys do, while a cell is being edited and otherwise.
public partial class GridEditor
{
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
        if (_source.RowCount == 0 || _source.ColumnCount == 0) return;

        if (!_editing && PicksFromList)
        {
            OpenPicker(e.KeyChar.ToString());
            e.Handled = true;
            return;
        }
        if (!_editing) BeginEdit(replace: true); // typing over a selected cell replaces its content
        Insert(e.KeyChar.ToString());
        e.Handled = true;
    }

    /// <summary>Ctrl+Enter inserts a row below the current one, Ctrl+Shift+Enter above it.</summary>
    private bool HandleInsertRowKey(KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter || !e.Control || e.Alt || !_source.CanInsertRows) return false;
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
        if (_source.RowCount == 0 || _source.ColumnCount == 0) return false;

        bool ctrl = e.Control, shift = e.Shift;
        int cols = _source.ColumnCount;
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
            case Keys.End: SelectCell(ctrl ? RowShownAt(_source.ShownCount - 1) : _curRow, cols - 1); return true;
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
                if (shift || e.Alt) Insert("\n");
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
                if (_edit.MoveLines(-1, shift)) AfterCaretMoved();
                else if (!shift) SelectCell(RowFromCurrent(-1), _curCol);
                return true;
            case Keys.Down:
                if (_edit.MoveLines(1, shift)) AfterCaretMoved();
                else if (!shift) SelectCell(RowFromCurrent(1), _curCol);
                return true;

            // Caret movement; Shift extends the selection, Ctrl jumps by word.
            case Keys.Left:
                _edit.MoveLeft(byWord: ctrl, extend: shift);
                AfterCaretMoved();
                return true;
            case Keys.Right:
                _edit.MoveRight(byWord: ctrl, extend: shift);
                AfterCaretMoved();
                return true;
            case Keys.Home:
                if (ctrl) _edit.MoveTo(0, shift);
                else _edit.MoveToLineStart(shift);
                AfterCaretMoved();
                return true;
            case Keys.End:
                if (ctrl) _edit.MoveTo(_edit.Text.Length, shift);
                else _edit.MoveToLineEnd(shift);
                AfterCaretMoved();
                return true;

            // Deleting
            case Keys.Back: ChangeText(edit => edit.DeleteBack(byWord: ctrl)); return true;
            case Keys.Delete: ChangeText(edit => edit.DeleteForward(byWord: ctrl)); return true;

            // Select all / clipboard
            case Keys.A when ctrl:
                _edit.SelectAll();
                AfterCaretMoved();
                return true;
            case Keys.C when ctrl:
                CopyText(_edit.SelectedText); // which does nothing without a selection
                return true;
            case Keys.X when ctrl:
                if (_edit.HasSelection)
                {
                    CopyText(_edit.SelectedText);
                    Insert(string.Empty);
                }
                return true;
            case Keys.V when ctrl:
                Insert(GetClipboard());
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
        if (col >= _source.ColumnCount) { col = 0; position++; }
        else if (col < 0) { col = _source.ColumnCount - 1; position--; }
        // On to another row, a column that fills itself in is passed over: nothing has to be typed there.
        if (position != PositionOf(_curRow) && col == _source.SelfFillingColumn && _source.ColumnCount > 1)
            col += direction > 0 ? (col == 0 ? 1 : 0) : (col == _source.ColumnCount - 1 ? -1 : 0);
        if (position < 0) return;
        if (position >= _source.ShownCount) InsertRow(int.MaxValue, column: col); // Tab past the last cell starts a new row
        else SelectCell(RowShownAt(position), col);
    }
}