namespace Columnwright;

/// <summary>What kind of value a cell shows, which decides its colour.</summary>
public enum GridCellKind { Text, Formula, Waiting, Error, Link, BrokenLink }

/// <summary>One of the labelled pieces a cell can show in place of text, such as a link to a row.</summary>
/// <param name="Table">With <paramref name="Row"/>, where a double-click goes; a row of -1 goes nowhere.</param>
public readonly record struct GridChip(string Text, bool Broken, string? Table, int Row);

/// <summary>A row of the list that a cell is chosen from.</summary>
public sealed record GridChoice(string Id, string Name, string Detail);

/// <summary>The list that drops down from a cell that is chosen from one.</summary>
/// <param name="Title">What is being searched.</param>
/// <param name="Chosen">The IDs the cell holds now.</param>
/// <param name="Several">Whether the cell can hold more than one.</param>
/// <param name="Add">Adds a choice of the given name and returns its ID; null if that can't be done.</param>
/// <param name="Choose">Given an ID (empty to clear) and whether it is now wanted.</param>
public sealed record GridPickList(string Title, IReadOnlyList<GridChoice> Choices, IReadOnlyList<string> Chosen,
    bool Several, Func<string, string?>? Add, Action<string, bool> Choose);

/// <summary>What clicking on a cell writes into the text being typed (nothing if null), and what to say about it.</summary>
public readonly record struct GridPick(string? Text, string? Note);

/// <summary>A cell, or a whole column when the row is -1.</summary>
public readonly record struct GridPlace(int Row, int Column);

/// <summary>A block of cells: its first and last, as rows of the data, and how many rows are shown between them.</summary>
public readonly record struct GridArea(int Row, int Column, int LastRow, int LastColumn, int Rows);

/// <summary>A row that went to another place, and what to tell the user.</summary>
public readonly record struct GridMove(int From, int To, string Notice);

/// <summary>Where to go after undoing or redoing.</summary>
public sealed record GridUndo(int Row, int Column, GridArea? Area, bool RowsChanged, bool OthersInPlace);

/// <summary>A block of text to be pasted, its first cell at Row and Column, and where the user is.</summary>
public sealed record GridPaste(int Row, int Column, int CurrentRow, int CurrentColumn, IReadOnlyList<string[]> Block);

/// <summary>What pasting did.</summary>
/// <param name="Row">Where the current cell goes.</param>
/// <param name="Area">What to select; null if the rows are no longer where they were pasted.</param>
/// <param name="ReorderedTo">If the rows were put in another order, the number the current row has now.</param>
public sealed record GridPasted(int Row, GridArea? Area, bool RowsChanged, int? ReorderedTo, string? Notice);

/// <summary>A question to ask before something that loses information is done.</summary>
public sealed record GridWarning(string Title, string Text);

public sealed class GridStructureChangedEventArgs : EventArgs
{
    public GridStructureChangedEventArgs(bool columnsChanged, int firstChangedRow, bool columnSchemaChanged = false)
    {
        ColumnsChanged = columnsChanged;
        FirstChangedRow = firstChangedRow;
        ColumnSchemaChanged = columnSchemaChanged;
    }

    /// <summary>A column was added, removed, renamed, or resized.</summary>
    public bool ColumnsChanged { get; }

    /// <summary>First row that was added or whose height changed; int.MaxValue if no row changed.</summary>
    public int FirstChangedRow { get; }

    /// <summary>Columns were added or removed, so their numbers may have shifted.</summary>
    public bool ColumnSchemaChanged { get; }
}
