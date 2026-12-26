using System.ComponentModel;

namespace Columnwright;

// Undo and redo of what was done in the grid: cells and rows, of any table. EditHistory.cs keeps the steps and changes the
// tables; here the grid follows along, going to the cells that changed. (The rest is in MainForm.Undo.cs.)
public sealed partial class GridEditor
{
    private readonly EditHistory _history;

    [Browsable(false)] internal bool CanUndo => _history.CanUndo;
    [Browsable(false)] internal bool CanRedo => _history.CanRedo;

    public void Undo()
    {
        if (_editing) return;
        if (!_history.CanUndo)
        {
            NothingToUndo?.Invoke(this, EventArgs.Empty);
            return;
        }
        _looseRow = -1; // it goes back to where it was, not on to its place
        GoToChange(_history.Undo(ShowTable));
    }

    public void Redo()
    {
        if (_editing) return;
        if (!_history.CanRedo)
        {
            NothingToRedo?.Invoke(this, EventArgs.Empty);
            return;
        }
        _looseRow = -1;
        GoToChange(_history.Redo(ShowTable));
    }

    /// <summary>Goes to what was just undone or redone.</summary>
    private void GoToChange(StepsTaken? taken)
    {
        if (taken == null) return;
        if (taken.RowsChanged)
        {
            LayOutPlacedRow();
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        var step = taken.Last;
        SelectCell(step.Row, step.Column);
        SelectArea(step.Row, step.Column, step.Area);
        if (taken.OthersInPlace) CurrentCellChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Record(EditStep step)
    {
        _history.Record(step);
        Recorded?.Invoke();
    }

    /// <summary>Hands over the cell edits, leaving none, now about the tables that <paramref name="copyOf"/> gives.</summary>
    internal EditHistory.Kept TakeHistory(Func<GridModel, GridModel> copyOf)
    {
        var kept = _history.Take(copyOf);
        _looseRow = -1;
        return kept;
    }

    /// <summary>Goes on with cell edits that were handed over.</summary>
    internal void PutHistory(EditHistory.Kept kept)
    {
        _history.Put(kept);
        _looseRow = -1;
    }

    /// <summary>Forgets what was undone, because something else is about to be done instead.</summary>
    internal void ForgetRedo() => _history.ForgetRedo();

    /// <summary>Forgets the cell edits, after a change to the workbook that they can no longer be taken back across.</summary>
    internal void ClearUndo()
    {
        _history.Clear();
        _looseRow = -1;
    }
}
