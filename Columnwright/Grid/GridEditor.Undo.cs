using System.ComponentModel;

namespace Columnwright;

// Undo and redo of what was done in the grid: cells and rows, of any table. (The rest is in MainForm.Undo.cs.)
public sealed partial class GridEditor
{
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

    /// <summary>True if all that happened to the columns is that Columnwright put its ID column after them.</summary>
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

    /// <summary>Forgets the cell edits, after a change to the workbook that they can no longer be taken back across.</summary>
    internal void ClearUndo()
    {
        _undo.Clear();
        _redo.Clear();
        _looseRow = -1;
    }
}
