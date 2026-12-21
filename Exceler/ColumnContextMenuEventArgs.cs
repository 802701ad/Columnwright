namespace Exceler;

public sealed class ColumnContextMenuEventArgs : EventArgs
{
    public ColumnContextMenuEventArgs(int columnIndex, bool isHeader, Point location)
    {
        ColumnIndex = columnIndex;
        IsHeader = isHeader;
        Location = location;
    }

    public int ColumnIndex { get; }
    public bool IsHeader { get; }
    public Point Location { get; }
}
