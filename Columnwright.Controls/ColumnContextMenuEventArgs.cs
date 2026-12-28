namespace Columnwright;

public sealed class ColumnContextMenuEventArgs : EventArgs
{
    public ColumnContextMenuEventArgs(int columnIndex, bool isHeader, Point location, int rowIndex = -1)
    {
        ColumnIndex = columnIndex;
        IsHeader = isHeader;
        Location = location;
        RowIndex = rowIndex;
    }

    public int ColumnIndex { get; }

    /// <summary>The row right-clicked (on a cell or its row number), or -1.</summary>
    public int RowIndex { get; }

    public bool IsHeader { get; }
    public Point Location { get; }
}
