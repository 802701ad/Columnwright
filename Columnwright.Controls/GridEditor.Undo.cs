using System.ComponentModel;

namespace Columnwright;

// Undo and redo. The source keeps what was done and takes it back; here the grid follows along, going to the cells that
// changed.
public partial class GridEditor
{
    [Browsable(false)] public bool CanUndo => _source.CanUndo;
    [Browsable(false)] public bool CanRedo => _source.CanRedo;

    public void Undo()
    {
        if (_editing) return;
        if (!_source.CanUndo)
        {
            NothingToUndo?.Invoke(this, EventArgs.Empty);
            return;
        }
        GoToChange(_source.Undo());
    }

    public void Redo()
    {
        if (_editing) return;
        if (!_source.CanRedo)
        {
            NothingToRedo?.Invoke(this, EventArgs.Empty);
            return;
        }
        GoToChange(_source.Redo());
    }

    /// <summary>Goes to what was just undone or redone.</summary>
    private void GoToChange(GridUndo? change)
    {
        if (change == null) return;
        if (change.RowsChanged)
        {
            LayOutPlacedRow();
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        SelectCell(change.Row, change.Column);
        SelectArea(change.Area);
        if (change.OthersInPlace) OnCurrentCellChanged();
    }
}