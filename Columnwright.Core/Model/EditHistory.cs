namespace Columnwright;

/// <summary>One cell of a step's own row, with its source before and after.</summary>
internal readonly record struct CellEdit(int Column, string Old, string New);

/// <summary>
/// One thing done in the grid that Ctrl+Z takes back. Either a change to a block of cells (<paramref name="Pasted"/>), rows
/// that were deleted, rows that went to their places, or a step on one row: some of its cells changed, or the whole row
/// was inserted. The change has been made already when a step is recorded.
/// </summary>
/// <param name="Row">With <paramref name="Column"/>, the cell to go to when the step is undone or redone.</param>
/// <param name="Inserted">The cells of the row that was inserted at <paramref name="Row"/>.</param>
/// <param name="Position">Where an inserted row showed, to put it back there.</param>
/// <param name="Appended">How many rows were added at the end to make room for <paramref name="Pasted"/>.</param>
/// <param name="Area">The last cell of the block changed, which begins at Row and Column, and how many rows it has.</param>
/// <param name="Linked">Cells changed so that a link comes to hold what was chosen, maybe in other tables.</param>
/// <param name="AppendedTo">The table that a row was added to, for the cells in <paramref name="Linked"/>.</param>
/// <param name="Moved">A row that went to its place in the table's order, after everything else in the step.</param>
/// <param name="Arranged">The same for all rows (see <see cref="GridModel.Reorder"/>).</param>
/// <param name="Chained">A consequence of the step before, undone and redone along with it.</param>
internal sealed record EditStep(int Row, int Column, CellEdit[]? Cells = null,
    string[]? Inserted = null, int Position = 0,
    DeletedRow[]? Deleted = null,
    CellChange[]? Pasted = null, int Appended = 0, (int Row, int Column, int Rows)? Area = null,
    CellChange[]? Linked = null, GridModel? AppendedTo = null,
    (int From, int To)? Moved = null, int[]? Arranged = null,
    bool Chained = false)
{
    /// <summary>The table the step was taken in. Set as it is recorded.</summary>
    public GridModel? Table { get; init; }
}

/// <summary>What undoing or redoing did.</summary>
/// <param name="Last">The last step gone through, which says where to go.</param>
/// <param name="RowsChanged">Rows were added or removed.</param>
/// <param name="OthersInPlace">The same place may now hold another row.</param>
internal sealed record StepsTaken(EditStep Last, bool RowsChanged, bool OthersInPlace);

/// <summary>
/// The changes to cells and rows, of any table, that can be undone and redone one by one. The grid records what it did and
/// shows the result; everything done to the tables is here. (Changes to columns and tables are in <see cref="Document"/>.)
/// </summary>
internal sealed class EditHistory
{
    private readonly Stack<EditStep> _undo = new();
    private readonly Stack<EditStep> _redo = new();
    private GridModel _table;
    private int _columnsKnown; // how many columns the table had when last looked at

    public EditHistory(GridModel table)
    {
        _table = table;
        _columnsKnown = table.ColumnCount;
    }

    /// <summary>The table shown, which is the one that steps are taken in.</summary>
    public GridModel Table
    {
        get => _table;
        set
        {
            _table = value;
            _columnsKnown = value.ColumnCount;
        }
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Notes a step that has just been taken. What was undone before can't be redone after it.</summary>
    public void Record(EditStep step)
    {
        _undo.Push(step with { Table = _table });
        _redo.Clear();
    }

    /// <summary>Takes back the last step, along with the one it is a consequence of.</summary>
    /// <param name="show">
    /// Shows the table that a step was taken in, by setting <see cref="Table"/>. While it can't, the step stays where it is.
    /// </param>
    /// <returns>Null if nothing was undone.</returns>
    public StepsTaken? Undo(Func<GridModel, bool>? show = null)
    {
        StepsTaken? taken = null;
        while (_undo.TryPeek(out var step) && GoTo(step, show))
        {
            _redo.Push(_undo.Pop());
            TakeBack(step);
            taken = Add(taken, step);
            if (!step.Chained) break;
        }
        return taken;
    }

    /// <summary>Takes the last step undone again, along with its consequences. See <see cref="Undo"/>.</summary>
    public StepsTaken? Redo(Func<GridModel, bool>? show = null)
    {
        StepsTaken? taken = null;
        while (_redo.TryPeek(out var step) && (taken == null || step.Chained) && GoTo(step, show))
        {
            _undo.Push(_redo.Pop());
            DoAgain(step);
            taken = Add(taken, step);
        }
        return taken;
    }

    /// <summary>Forgets what was undone, because something else is about to be done instead.</summary>
    public void ForgetRedo() => _redo.Clear();

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    /// <summary>
    /// The columns of the table shown have changed, and steps can't be taken back across that: they are forgotten. They
    /// don't mind Columnwright putting its ID column after the others, which happens on every first save.
    /// </summary>
    /// <returns>True if the steps were forgotten.</returns>
    public bool ColumnsChanged()
    {
        int before = _columnsKnown;
        _columnsKnown = _table.ColumnCount;
        if (_columnsKnown == before + 1 && RowIds.IsIdColumn(_table.Columns[before].Header)) return false;
        Clear();
        return true;
    }

    // ── handing over ────────────────────────────────────────────────────

    /// <summary>The steps that could be undone and redone at some moment, the latest first.</summary>
    internal sealed record Kept(IReadOnlyList<EditStep> Undo, IReadOnlyList<EditStep> Redo);

    /// <summary>Hands over the steps, leaving none, with the tables they are about replaced by those that <paramref name="copyOf"/> gives.</summary>
    public Kept Take(Func<GridModel, GridModel> copyOf)
    {
        CellChange[]? About(CellChange[]? changes) => changes?.Select(c => c with { Table = copyOf(c.Table) }).ToArray();
        EditStep Copy(EditStep step) => step with
        {
            Table = copyOf(step.Table!),
            AppendedTo = step.AppendedTo is { } to ? copyOf(to) : null,
            Linked = About(step.Linked),
            Pasted = About(step.Pasted)
        };
        var kept = new Kept(_undo.Select(Copy).ToArray(), _redo.Select(Copy).ToArray());
        Clear();
        return kept;
    }

    /// <summary>Goes on with the steps that <see cref="Take"/> handed over, instead of the present ones.</summary>
    public void Put(Kept kept)
    {
        Clear();
        foreach (var step in kept.Undo.Reverse()) _undo.Push(step);
        foreach (var step in kept.Redo.Reverse()) _redo.Push(step);
    }

    // ── one step ────────────────────────────────────────────────────────

    private bool GoTo(EditStep step, Func<GridModel, bool>? show)
    {
        if (ReferenceEquals(step.Table, _table)) return true;
        return step.Table is { } table && show?.Invoke(table) == true && ReferenceEquals(table, _table);
    }

    private static StepsTaken Add(StepsTaken? before, EditStep step) => new(step,
        before?.RowsChanged == true || step.Inserted != null || step.Deleted != null || step.Appended > 0,
        before?.OthersInPlace == true || step.Deleted != null || step.Moved != null || step.Arranged != null);

    // The parts of a step are taken back in the opposite order to that in which they are done again.

    private static void TakeBack(EditStep step)
    {
        var table = step.Table!;
        if (step.Moved is { } move) table.MoveRow(move.To, move.From);
        if (step.Arranged != null) table.Reorder(GridModel.Inverse(step.Arranged));
        if (step.Linked != null)
            foreach (var cell in step.Linked.Reverse())
                cell.Table.SetCell(cell.Row, cell.Column, cell.Old);
        step.AppendedTo?.RemoveRow(step.AppendedTo.RowCount - 1);
        if (step.Cells != null)
            foreach (var cell in step.Cells)
                table.SetCell(step.Row, cell.Column, cell.Old);
        if (step.Deleted != null) table.RestoreRows(step.Deleted);
        if (step.Inserted != null) table.RemoveRow(step.Row);
        if (step.Pasted != null)
        {
            table.BeginUpdate();
            GridModel.Replay(step.Pasted, undo: true);
            for (int i = 0; i < step.Appended; i++)
                table.RemoveRow(table.RowCount - 1);
            table.EndUpdate();
        }
    }

    private static void DoAgain(EditStep step)
    {
        var table = step.Table!;
        if (step.Pasted != null)
        {
            table.BeginUpdate();
            for (int i = 0; i < step.Appended; i++)
                table.AddRow();
            GridModel.Replay(step.Pasted, undo: false);
            table.EndUpdate();
        }
        if (step.Inserted != null)
        {
            table.InsertRow(step.Row, step.Inserted);
            table.View.Place(step.Row, step.Position);
        }
        if (step.Deleted != null) table.RemoveRows(step.Deleted.Select(d => d.Row).ToArray());
        if (step.Cells != null)
            foreach (var cell in step.Cells)
                table.SetCell(step.Row, cell.Column, cell.New);
        step.AppendedTo?.AddRow();
        if (step.Linked != null)
            foreach (var cell in step.Linked)
                cell.Table.SetCell(cell.Row, cell.Column, cell.New);
        if (step.Moved is { } move) table.MoveRow(move.From, move.To);
        if (step.Arranged != null) table.Reorder(step.Arranged);
    }
}
