namespace Columnwright;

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

    /// <summary>
    /// What a cell holds once the text is replaced in it, everywhere it is, or null if it isn't there to be replaced. Only
    /// what was typed into a cell is changed: see <see cref="ComesFrom"/>.
    /// </summary>
    public static string? Replaced(GridModel model, int row, int column, string what, string with)
    {
        if (what.Length == 0 || ComesFrom(model, row, column, what) != null) return null;
        string source = model.GetSource(row, column);
        return source.Contains(what, StringComparison.OrdinalIgnoreCase)
            ? source.Replace(what, with, StringComparison.OrdinalIgnoreCase)
            : null;
    }

    /// <summary>
    /// What a cell with the text has it from, if it wasn't typed there: a formula, a link and so on. Null if it was. Then
    /// replacing it would change something else than what is seen.
    /// </summary>
    public static string? ComesFrom(GridModel model, int row, int column, string what) =>
        model.IsFormula(row, column) ? "formulas"
        : model.IsChips(column) ? "links"
        : column == model.IdColumn ? "IDs"
        : column == model.RowNumberColumn ? "row numbers"
        : !model.GetSource(row, column).Contains(what, StringComparison.OrdinalIgnoreCase) ? "column formats"
        : null;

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