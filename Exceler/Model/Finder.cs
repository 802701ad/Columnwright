namespace Exceler;

/// <summary>
/// What Ctrl+F looks for: text in what the cells show, whatever its capitals. Places found are numbers in the order they are
/// gone through, so that stepping from one to the next is the same for a table and for text: in a table, cell by cell along
/// the rows as shown (<see cref="Place"/>); in text, the character it starts at.
/// </summary>
internal static class Finder
{
    private const int GuidLength = 36, GuidStart = 8;

    /// <summary>
    /// True if the cell shows the text, or would without its column's format: 1234.5 is found where $1,234.50 shows.
    /// </summary>
    /// <remarks>
    /// The random IDs hold every short run of digits somewhere, so those are found only by at least the eight characters
    /// that they start with. A link is found by the name it shows, not by its ID.
    /// </remarks>
    public static bool Matches(GridModel model, int row, int column, string what)
    {
        if (what.Length == 0) return false;
        string shown = model.GetDisplay(row, column);
        if (shown.Contains(what, StringComparison.OrdinalIgnoreCase))
            return what.Length >= GuidStart || shown.Length != GuidLength ||
                   !RowIds.IsIdColumn(model.Columns[column].Header) || !Guid.TryParse(shown, out _);
        return model.Columns[column].Format is { } format && !format.IsLink && !model.IsBacklinks(column) &&
               model.GetCell(row, column).Contains(what, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The place of a cell, by the position at which its row shows.</summary>
    public static long Place(GridModel model, int position, int column) => (long)position * model.ColumnCount + column;

    /// <summary>The cell at a place.</summary>
    public static (int Row, int Column) CellAt(GridModel model, long place) =>
        (model.View.ModelRow((int)(place / model.ColumnCount)), (int)(place % model.ColumnCount));

    /// <summary>Every cell with the text, among the rows shown.</summary>
    public static List<long> InTable(GridModel model, string what)
    {
        var found = new List<long>();
        if (what.Length == 0) return found;
        for (int position = 0; position < model.View.Count; position++)
        {
            int row = model.View.ModelRow(position);
            for (int column = 0; column < model.ColumnCount; column++)
                if (Matches(model, row, column, what)) found.Add(Place(model, position, column));
        }
        return found;
    }

    /// <summary>Where the text starts, each time it is there.</summary>
    public static List<long> InText(string text, string what)
    {
        var found = new List<long>();
        if (what.Length == 0) return found;
        for (int i = 0; (i = text.IndexOf(what, i, StringComparison.OrdinalIgnoreCase)) >= 0; i += what.Length)
            found.Add(i);
        return found;
    }

    /// <summary>
    /// The index of the next place found after <paramref name="from"/>, or the one before it; at the end it starts over.
    /// -1 if nothing was found.
    /// </summary>
    /// <param name="orHere">Whether <paramref name="from"/> itself will do.</param>
    public static int Step(List<long> found, long from, bool forward, bool orHere = false)
    {
        if (found.Count == 0) return -1;
        int at = found.BinarySearch(from);
        if (at >= 0 && orHere) return at;
        int next = at >= 0 ? at + (forward ? 1 : -1) : forward ? ~at : ~at - 1;
        return (next + found.Count) % found.Count;
    }
}