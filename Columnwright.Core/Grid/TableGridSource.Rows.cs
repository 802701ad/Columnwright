namespace Columnwright;

// Rows, blocks of cells and undo.
internal sealed partial class TableGridSource
{
    // ── keeping the table's order ───────────────────────────────────────

    public override int SelfFillingColumn => _model.RowNumberColumn;
    public override int ChangedRow => _looseRow;
    public override void MarkChanged(int row)
    {
        if (!_model.IsBlankRow(row)) _looseRow = row;
    }

    /// <summary>
    /// Puts the row that was being changed in its place in the table's order. Undo takes it back together with the change
    /// that moved it.
    /// </summary>
    public override GridMove? Settle(int currentColumn)
    {
        int from = _looseRow;
        _looseRow = -1;
        if (from < 0 || from >= _model.RowCount) return null;

        int to = _model.PlaceOf(from);
        if (to == from) return null;
        _model.MoveRow(from, to);
        Record(new EditStep(to, currentColumn, Moved: (from, to), Chained: true));
        return new GridMove(from, to,
            $"The row went to its place by {_model.RowOrder!.Describe()}: it is now row {to + 1:N0}. Ctrl+Z puts it back.");
    }

    /// <summary>
    /// Puts every row in its place in the table's order, numbering those that need it, as one undoable step. Null if
    /// nothing changed; otherwise the number <paramref name="currentRow"/> has now.
    /// </summary>
    public int? Arrange(int currentRow, int currentColumn, bool withLastStep = false)
    {
        _looseRow = -1;
        if (_model.RowOrder is not { } order) return null;

        var numbered = _model.NumberNewRows();
        var rows = _model.Arrangement(order);
        if (rows == null && numbered.Count == 0) return null;
        if (rows != null)
        {
            OnRearranging();
            _model.Reorder(rows);
            if (currentRow < rows.Length) currentRow = Array.IndexOf(rows, currentRow);
        }
        Record(new EditStep(currentRow, currentColumn,
            Pasted: numbered.Count > 0 ? numbered.ToArray() : null, Arranged: rows, Chained: withLastStep));
        return currentRow;
    }

    // ── rows ────────────────────────────────────────────────────────────

    public override bool IsBlankRow(int row) => _model.IsBlankRow(row);
    public override bool CanInsertRows => _model.ColumnCount > 0;
    public override bool CanDeleteRows => true;

    /// <summary>Without values, a new row gets the formulas of the calculated columns, taken from the current row.</summary>
    public override int InsertRow(int index, int currentRow, int currentColumn, IReadOnlyList<string>? values)
    {
        index = Math.Clamp(index, 0, _model.RowCount);
        var cells = values?.ToArray() ?? _model.NewRowValues(_model.RowCount > 0 ? currentRow : -1);
        // Where it shows: above the current row, or below it, or at the end.
        int position = index >= _model.RowCount && index != currentRow + 1 ? _model.View.Count
            : index == currentRow ? PositionOf(currentRow)
            : PositionOf(currentRow) + 1;
        _model.InsertRow(index, cells);
        if (_model.View.IsActive) _model.View.Place(index, position);
        if (!_model.IsBlankRow(index)) _model.ApplyDefaults(index);
        var inserted = Enumerable.Range(0, _model.ColumnCount).Select(c => _model.GetSource(index, c)).ToArray();
        Record(new EditStep(index, currentColumn, Inserted: inserted, Position: position));
        return index;
    }

    public override GridWarning? DeleteWarning(IReadOnlyList<int> rows)
    {
        int linked = _model.CountLinksTo(rows.ToArray());
        if (linked == 0) return null;
        string these = rows.Count == 1 ? "this row" : "these rows";
        return new GridWarning(rows.Count == 1 ? "Delete row" : $"Delete {rows.Count:N0} rows",
            (linked == 1 ? $"1 cell links to {these} and will be broken." : $"{linked:N0} cells link to {these} and will be broken.") +
            $"\n\nDelete {(rows.Count == 1 ? "it" : "them")} anyway?");
    }

    /// <summary>
    /// A table keeps one row, cleared, because the Text view and .clrz files record columns through rows.
    /// </summary>
    public override bool DeleteRows(IReadOnlyList<int> rows, int currentColumn)
    {
        var taken = rows.ToArray();
        int first = taken[0];
        bool all = taken.Length == _model.RowCount, cleared = false;
        if (all)
        {
            cleared = SetRow(first, Enumerable.Repeat(string.Empty, _model.ColumnCount).ToArray(), currentColumn);
            taken = taken[1..];
            if (taken.Length == 0) return false;
        }
        Record(new EditStep(all ? taken[0] : first, currentColumn, Deleted: _model.RemoveRows(taken), Chained: cleared));
        _looseRow = -1;
        return true;
    }

    public override bool SetRow(int row, IReadOnlyList<string> values, int currentColumn)
    {
        if (row < 0 || row >= _model.RowCount) return false;

        var changes = new List<CellEdit>();
        for (int c = 0; c < _model.ColumnCount && c < values.Count; c++)
        {
            string old = _model.GetSource(row, c);
            string text = EditBuffer.Clean(values[c]);
            if (old != text) changes.Add(new CellEdit(c, old, text));
        }
        if (changes.Count == 0) return false;

        bool unused = _model.IsBlankRow(row);
        foreach (var cell in changes)
            _model.SetCell(row, cell.Column, cell.New);
        if (unused && !_model.IsBlankRow(row))
            changes.AddRange(_model.ApplyDefaults(row).Select(d => new CellEdit(d.Column, string.Empty, d.Value)));
        Record(new EditStep(row, currentColumn, changes.ToArray()));
        _looseRow = row;
        return true;
    }

    // ── blocks of cells ─────────────────────────────────────────────────

    public override string? Clear(int row, int column)
    {
        if (_model.FollowsColumnFormula(row, column))
            return "This cell follows its column's formula. To change that, right-click > Column Settings.";
        Write(row, column, string.Empty);
        return null;
    }

    public override string? Clear(IReadOnlyList<int> rows, int left, int right, GridArea area)
    {
        var changes = _model.ClearCells(rows.ToArray(), left, right);
        if (changes.Count > 0) RecordBlock(changes, area);
        else if (rows.Any(r => Enumerable.Range(left, right - left + 1).Any(c => _model.FollowsColumnFormula(r, c))))
            return "These cells follow their column's formula. To change that, right-click > Column Settings.";
        else if (left == right && left == _model.IdColumn) return "IDs stay, because other rows may link to them.";
        return null;
    }

    public override bool CanFill(int column) => _model.CanFill(column);

    public override void Fill(IReadOnlyList<int> source, IReadOnlyList<int> through, int left, int right, bool blanksOnly, GridArea area)
    {
        var changes = _model.FillCells(source.ToArray(), through.ToArray(), left, right, blanksOnly);
        if (changes.Count > 0) RecordBlock(changes, area);
    }

    /// <summary>Records a change to a block of cells that has been made, selected again when it is undone or redone.</summary>
    private void RecordBlock(List<CellChange> changes, GridArea area) =>
        Record(new EditStep(area.Row, area.Column, Pasted: changes.ToArray(), Area: (area.LastRow, area.LastColumn, area.Rows)));

    /// <summary>Replaces text in the cells at these places, as one undoable step. Returns how many changed.</summary>
    public int ReplaceIn(IEnumerable<long> places, string what, string with)
    {
        var changes = _model.ReplaceIn(places, what, with);
        if (changes.Count == 0) return 0;
        Record(new EditStep(changes[0].Row, changes[0].Column, Pasted: changes.ToArray()));
        return changes.Count;
    }

    /// <summary>Adds the rows that the block needs, and columns too if it is wider than the table.</summary>
    public override GridPasted? Paste(GridPaste paste)
    {
        var (row, col, block) = (paste.Row, paste.Column, paste.Block);
        int currentRow = paste.CurrentRow;
        int width = block.Max(r => r.Length);
        int? reordered = null;
        bool arranged = false, rowsChanged = false;

        // Sorted or filtered, the block goes into the rows as they are shown, and any more at the end of the table.
        int[]? targets = null;
        if (_model.View.IsActive)
        {
            int top = PositionOf(row), shown = _model.View.Count;
            targets = Enumerable.Range(0, block.Count)
                .Select(i => top + i < shown ? RowShownAt(top + i) : _model.RowCount + top + i - shown)
                .ToArray();
        }
        (int, int, int) PastedArea() => (targets?[^1] ?? row + block.Count - 1, Math.Min(col + width, _model.ColumnCount) - 1, block.Count);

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
                var (lastRow, lastColumn, rows) = PastedArea();
                Record(new EditStep(row, col,
                    Pasted: result.Changes.ToArray(), Appended: result.RowsAdded, Area: (lastRow, lastColumn, rows)));
                reordered = Arrange(currentRow, paste.CurrentColumn, withLastStep: true);
                arranged = reordered != null;
                row = reordered ?? currentRow; // where the first row pasted went
            }
            rowsChanged = true;
        }

        GridArea? area = null;
        if (!arranged)
        {
            var (lastRow, lastColumn, rows) = PastedArea();
            area = new GridArea(row, col, lastRow, lastColumn, rows);
        }
        return new GridPasted(row, area, rowsChanged, reordered,
            result == null ? null : Report(result, Math.Max(0, extra), arranged));
    }

    private string Report(PasteResult result, int columnsAdded, bool arranged)
    {
        string message = $"Pasted {result.Changes.Count:N0} cells";
        if (result.RowsAdded > 0) message += $", adding {result.RowsAdded:N0} rows";
        if (columnsAdded > 0) message += $" and {columnsAdded:N0} columns";
        if (arranged) message += $". The rows went to their places by {_model.RowOrder!.Describe()}";
        if (result.Skipped > 0) message += $". {result.Skipped:N0} were not pasted into ID or linked-row columns";
        return message + ". Ctrl+Z undoes it.";
    }

    // ── undo ────────────────────────────────────────────────────────────

    public override bool CanUndo => _history.CanUndo;
    public override bool CanRedo => _history.CanRedo;

    public override GridUndo? Undo()
    {
        _looseRow = -1; // it goes back to where it was, not on to its place
        return Where(_history.Undo(ShowTable));
    }

    public override GridUndo? Redo()
    {
        _looseRow = -1;
        return Where(_history.Redo(ShowTable));
    }

    private static GridUndo? Where(StepsTaken? taken)
    {
        if (taken == null) return null;
        var step = taken.Last;
        GridArea? area = step.Area is { } a ? new GridArea(step.Row, step.Column, a.Row, a.Column, a.Rows) : null;
        return new GridUndo(step.Row, step.Column, area, taken.RowsChanged, taken.OthersInPlace);
    }

    /// <summary>
    /// Enters several cells of one row, each as <see cref="Write"/> would, and as one step to undo. What a link cell
    /// is to list is given as IDs separated by commas.
    /// </summary>
    /// <returns>True if that changed anything.</returns>
    public bool EditRow(int row, IReadOnlyList<(int Column, string Text)> cells)
    {
        if (row < 0 || row >= _model.RowCount) return false;

        _together = 0;
        try
        {
            foreach (var (column, text) in cells)
                Write(row, column, EditBuffer.Clean(text));
            return _together > 0;
        }
        finally { _together = -1; }
    }

    private int _together = -1; // how many steps EditRow has recorded so far; -1 = it isn't at work

    private void Record(EditStep step)
    {
        if (_together >= 0 && _together++ > 0) step = step with { Chained = true };
        _history.Record(step);
        Recorded?.Invoke();
    }

    /// <summary>Hands over the cell edits, leaving none, now about the tables that <paramref name="copyOf"/> gives.</summary>
    public EditHistory.Kept TakeHistory(Func<GridModel, GridModel> copyOf)
    {
        var kept = _history.Take(copyOf);
        _looseRow = -1;
        return kept;
    }

    /// <summary>Goes on with cell edits that were handed over.</summary>
    public void PutHistory(EditHistory.Kept kept)
    {
        _history.Put(kept);
        _looseRow = -1;
    }

    /// <summary>Forgets what was undone, because something else is about to be done instead.</summary>
    public void ForgetRedo() => _history.ForgetRedo();

    /// <summary>Forgets the cell edits, after a change to the workbook that they can no longer be taken back across.</summary>
    public void ClearUndo()
    {
        _history.Clear();
        _looseRow = -1;
    }
}
