namespace Columnwright;

public sealed class CellChangedEventArgs : EventArgs
{
    public CellChangedEventArgs(int row, int column)
    {
        Row = row;
        Column = column;
    }

    public int Row { get; }
    public int Column { get; }
}
