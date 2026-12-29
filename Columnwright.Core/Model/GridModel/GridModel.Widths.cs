namespace Columnwright;

// How wide the columns are, in characters: as chosen, or else fitted to what they hold.
public sealed partial class GridModel
{
    /// <summary>Text with more than one line, or too long to read in a box of one line.</summary>
    internal static bool IsLongText(string text) => text.Length > 60 || text.AsSpan().IndexOfAny('\r', '\n') >= 0;

    /// <summary>Whether any row has long text typed in the column. Formulas don't count.</summary>
    internal bool HoldsLongText(int column) =>
        _rows.Any(row => IsLongText(row[column]) && !FormulaSyntax.IsFormula(row[column]));

    private const int MinFittedWidth = 8;
    private const int MaxFittedWidth = 40;   // wider than the 36 characters of an ID
    private const int FittedRows = 1000;     // how many of the first rows a column is fitted to
    private const int HeaderMarks = 2;       // room beside a name for the mark of a formula or of sorting

    // Beside _columns: the width of each column while none is chosen; 0 = not fitted yet. A column doesn't change its
    // width while its cells are being filled in, so this stays as it is until the file is opened again.
    private readonly List<int> _fittedWidths = new();

    /// <summary>How many characters wide a column is shown. Fits it to its contents the first time, if no width was chosen.</summary>
    public int GetColumnWidth(int column)
    {
        if (_columns[column].Width is { } chosen) return chosen;
        if (_fittedWidths[column] == 0) _fittedWidths[column] = FittedWidth(column);
        return _fittedWidths[column];
    }

    /// <summary>Chooses the width of a column, in characters. Null leaves it to what the column holds.</summary>
    public void SetColumnWidth(int column, int? width)
    {
        int? w = width is { } wanted ? Math.Clamp(wanted, 1, GridColumn.MaxWidth) : null;
        if (_columns[column].Width == w) return;
        _columns[column] = _columns[column] with { Width = w };
        RaiseStructureChanged(true, int.MaxValue);
    }

    /// <summary>
    /// Makes a column just wide enough for all it holds. That is a chosen width only if it differs from what the column
    /// would get by itself.
    /// </summary>
    public void FitColumn(int column)
    {
        int all = Math.Clamp(LongestText(column, _rows.Count), 1, GridColumn.MaxWidth), before = GetColumnWidth(column);
        _fittedWidths[column] = FittedWidth(column);
        _columns[column] = _columns[column] with { Width = all == _fittedWidths[column] ? null : all };
        if (all != before) RaiseStructureChanged(true, int.MaxValue);
    }

    /// <summary>Shows the columns as wide as those of the same name in the table that this one takes the place of.</summary>
    internal void KeepFittedWidths(GridModel previous)
    {
        for (int c = 0; c < _columns.Count; c++)
            if (previous._columns.FindIndex(p => p.Header == _columns[c].Header) is >= 0 and var old)
                _fittedWidths[c] = previous._fittedWidths[old];
    }

    private int FittedWidth(int column) =>
        Math.Clamp(LongestText(column, Math.Min(_rows.Count, FittedRows)), MinFittedWidth, MaxFittedWidth);

    /// <summary>The length of the longest line that the column shows in its header or in its first rows.</summary>
    private int LongestText(int column, int rows)
    {
        bool links = IsChips(column);
        int longest = TextLines.LongestLine(_columns[column].Header) + HeaderMarks +
                      (IsBacklinks(column) || column == NameColumn ? 2 : 0); // these have a mark before the name
        for (int r = 0; r < rows; r++)
            longest = Math.Max(longest, TextLines.LongestLine(GetDisplay(r, column)) + (links ? 2 * LinkItems(r, column).Count : 0));
        return longest;
    }
}
