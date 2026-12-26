namespace Columnwright;

public sealed class StructureChangedEventArgs : EventArgs
{
    public StructureChangedEventArgs(bool columnsChanged, int firstChangedRow, bool columnSchemaChanged = false)
    {
        ColumnsChanged = columnsChanged;
        FirstChangedRow = firstChangedRow;
        ColumnSchemaChanged = columnSchemaChanged;
    }

    /// <summary>A column was added, removed, renamed, or resized.</summary>
    public bool ColumnsChanged { get; }

    /// <summary>First row that was added or whose height changed; int.MaxValue if no row changed.</summary>
    public int FirstChangedRow { get; }

    /// <summary>Columns were added or removed (indices may have shifted).</summary>
    public bool ColumnSchemaChanged { get; }
}
