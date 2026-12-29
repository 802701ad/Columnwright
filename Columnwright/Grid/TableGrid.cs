using System.ComponentModel;

namespace Columnwright;

/// <summary>
/// The grid as Columnwright uses it: a <see cref="GridEditor"/> showing its tables through a
/// <see cref="TableGridSource"/>, with what only tables have, such as column formulas, a row order and links.
/// </summary>
internal sealed class TableGrid : GridEditor
{
    private readonly TableGridSource _tables = new();

    public TableGrid() => Source = _tables;

    /// <summary>The table shown.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public GridModel Model
    {
        get => _tables.Model;
        set => _tables.Model = value;
    }

    /// <inheritdoc cref="TableGridSource.Recorded"/>
    public event Action? Recorded
    {
        add => _tables.Recorded += value;
        remove => _tables.Recorded -= value;
    }

    /// <inheritdoc cref="TableGridSource.HistoryLost"/>
    public event Action? HistoryLost
    {
        add => _tables.HistoryLost += value;
        remove => _tables.HistoryLost -= value;
    }

    /// <inheritdoc cref="TableGridSource.ShowTable"/>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<GridModel, bool>? ShowTable
    {
        get => _tables.ShowTable;
        set => _tables.ShowTable = value;
    }

    /// <inheritdoc cref="TableGridSource.RunReversibly"/>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Action<string, Action>? RunReversibly
    {
        get => _tables.RunReversibly;
        set => _tables.RunReversibly = value;
    }

    /// <summary>Sorts or filters what is shown. See <see cref="GridEditor.ChangeShown"/>.</summary>
    public void ChangeView(Action<RowView> change, bool stay = false) => ChangeShown(() => change(Model.View), stay);

    /// <summary>Goes to a row that a link cell lists.</summary>
    public void Follow(LinkItem item) => Follow(TableGridSource.ChipOf(item));

    /// <inheritdoc cref="TableGridSource.EditRow"/>
    public bool EditRow(int row, IReadOnlyList<(int Column, string Text)> cells)
    {
        CommitEdit();
        return _tables.EditRow(row, cells);
    }

    /// <summary>Gives up what the current cell holds of its own, so that it follows its column's formula again.</summary>
    public void UseColumnFormula()
    {
        CommitEdit();
        if (CurrentRow < Model.RowCount && CurrentColumn < Model.ColumnCount && Model.IsException(CurrentRow, CurrentColumn))
            _tables.Write(CurrentRow, CurrentColumn, string.Empty);
    }

    /// <summary>
    /// Puts every row in its place in the table's order, numbering those that need it, as one undoable step. Returns true
    /// if anything changed.
    /// </summary>
    public bool ArrangeRows(bool withLastStep = false)
    {
        CommitEdit();
        return ShowArranged(_tables.Arrange(CurrentRow, CurrentColumn, withLastStep));
    }

    /// <summary>Replaces text in the cells at these places, as one undoable step. Returns how many changed.</summary>
    public int ReplaceIn(IEnumerable<long> places, string what, string with)
    {
        CommitEdit();
        int changed = _tables.ReplaceIn(places, what, with);
        if (changed == 0) return 0;
        ArrangeRows(withLastStep: true);
        OnCurrentCellChanged();
        return changed;
    }

    public EditHistory.Kept TakeHistory(Func<GridModel, GridModel> copyOf) => _tables.TakeHistory(copyOf);
    public void PutHistory(EditHistory.Kept kept) => _tables.PutHistory(kept);
    public void ForgetRedo() => _tables.ForgetRedo();
    public void ClearUndo() => _tables.ClearUndo();
}
