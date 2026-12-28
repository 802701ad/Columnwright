namespace Columnwright;

/// <summary>
/// The data behind a grid. Only the first five members have to be written; the rest give a plain grid as they are, and
/// are overridden for what the data can do besides: inserting rows, sorting, undo, formulas, links and so on.
/// Rows and columns are counted from 0. A "row" is a row of the data; a "position" is where it is shown, which differs
/// while the data is sorted or filtered.
/// </summary>
public abstract class GridSource
{
    // ── what every source says ──────────────────────────────────────────

    public abstract int ColumnCount { get; }
    public abstract int RowCount { get; }
    public abstract string Header(int column);

    /// <summary>What a cell shows.</summary>
    public abstract string GetText(int row, int column);

    /// <summary>Takes what the user entered in a cell, and raises <see cref="CellChanged"/> if that changed it.</summary>
    public abstract void Write(int row, int column, string text);

    // ── telling the grid ────────────────────────────────────────────────

    /// <summary>A cell of this row changed.</summary>
    public event Action<int>? CellChanged;

    /// <summary>Rows or columns were added, removed or resized.</summary>
    public event EventHandler<GridStructureChangedEventArgs>? StructureChanged;

    /// <summary>All the data is about to be swapped for other data, and then has been.</summary>
    public event Action? Replacing, Replaced;

    /// <summary>The rows are about to be put in another order, so that a selected block would no longer be the same rows.</summary>
    public event Action? Rearranging;

    protected void OnRearranging() => Rearranging?.Invoke();
    protected void OnCellChanged(int row) => CellChanged?.Invoke(row);
    protected void OnStructureChanged(GridStructureChangedEventArgs e) => StructureChanged?.Invoke(this, e);
    protected void OnReplacing() => Replacing?.Invoke();
    protected void OnReplaced() => Replaced?.Invoke();

    // ── text ────────────────────────────────────────────────────────────

    /// <summary>What editing a cell starts with.</summary>
    public virtual string GetEditText(int row, int column) => GetText(row, column);

    /// <summary>What a copied cell gives other programs.</summary>
    public virtual string GetCopyText(int row, int column) => GetText(row, column);

    /// <summary>What pasting a copied cell back into the grid enters.</summary>
    public virtual string GetCopySource(int row, int column) => GetEditText(row, column);

    // ── sizes, in characters and lines ──────────────────────────────────

    private readonly Dictionary<int, int> _widths = new();
    private readonly Dictionary<int, int> _heights = new();

    public virtual int GetColumnWidth(int column)
    {
        if (_widths.TryGetValue(column, out int width)) return width;
        int longest = TextLines.LongestLine(Header(column));
        for (int r = 0; r < Math.Min(RowCount, 1000); r++)
            longest = Math.Max(longest, TextLines.LongestLine(GetText(r, column)));
        return _widths[column] = Math.Clamp(longest + 1, 6, 40);
    }

    public virtual void SetColumnWidth(int column, int characters)
    {
        _widths[column] = Math.Max(1, characters);
        OnStructureChanged(new(columnsChanged: true, int.MaxValue));
    }

    /// <summary>Sizes a column to what it holds.</summary>
    public virtual void FitColumn(int column)
    {
        _widths.Remove(column);
        OnStructureChanged(new(columnsChanged: true, int.MaxValue));
    }

    /// <summary>The lines a row was given; 0 if it grows to fit its text.</summary>
    public virtual int GetRowHeight(int row) => _heights.GetValueOrDefault(row);

    public virtual void SetRowHeight(int row, int lines)
    {
        _heights[row] = lines;
        OnStructureChanged(new(columnsChanged: false, row));
    }

    /// <summary>The lines of text the tallest cell of a row has.</summary>
    public virtual int GetRowLines(int row)
    {
        int lines = 1;
        for (int c = 0; c < ColumnCount; c++) lines = Math.Max(lines, TextLines.CountLines(GetText(row, c)));
        return lines;
    }

    // ── sorting and filtering ───────────────────────────────────────────

    public virtual int ShownCount => RowCount;
    public virtual int RowShownAt(int position) => position;

    /// <summary>Where a row is shown, or -1 if it isn't.</summary>
    public virtual int PositionOf(int row) => row >= 0 && row < RowCount ? row : -1;

    public virtual bool IsViewActive => false;
    public virtual bool IsSorted => false;

    /// <summary>What goes before a column's name to say it is sorted by or filtered.</summary>
    public virtual string ViewMark(int column) => string.Empty;

    /// <summary>Shows a row that the filter hides, because the user is being taken to it.</summary>
    public virtual void Reveal(int row)
    {
    }

    // ── how cells and headers look ──────────────────────────────────────

    public virtual GridCellKind GetKind(int row, int column) => GridCellKind.Text;

    /// <summary>Whether a cell is drawn against its right edge, as numbers are.</summary>
    public virtual bool ShowsNumber(int row, int column) => false;

    /// <summary>The column that says what each row is, which is set apart from the others.</summary>
    public virtual bool IsTitleColumn(int column) => false;

    /// <summary>A cell that differs from what its column would have there, which is tinted.</summary>
    public virtual bool IsOverride(int row, int column) => false;

    /// <summary>Whether a header gets the f that marks a calculated column.</summary>
    public virtual bool HasFormulaMark(int column) => false;

    public virtual string HeaderPrefix(int column) => string.Empty;

    /// <summary>Whether a cell is marked while this text is searched for.</summary>
    public virtual bool Matches(int row, int column, string text) =>
        GetText(row, column).Contains(text, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The rows whose numbers are marked as wrong.</summary>
    public virtual IReadOnlySet<int> FlaggedRows() => new HashSet<int>();

    /// <summary>The cells that the current one gets its value from, which are outlined.</summary>
    public virtual IEnumerable<GridPlace> SourcesOf(int row, int column) => Enumerable.Empty<GridPlace>();

    /// <summary>What a cell shows as separate pieces; null if it shows text.</summary>
    public virtual IReadOnlyList<GridChip>? GetChips(int row, int column) => null;

    // ── tips ────────────────────────────────────────────────────────────

    /// <summary>Whether a pause over a cell, or a header (row -1), may have something to say. Cheap.</summary>
    public virtual bool HasTip(int row, int column) => false;

    public virtual string? GetTip(int row, int column) => null;

    // ── cells chosen from a list ────────────────────────────────────────

    public virtual bool PicksFromList(int row, int column) => false;
    public virtual GridPickList? GetPickList(int row, int column) => null;

    /// <summary>Whether a line above the grid shows what the cell shows, not what editing it would start with.</summary>
    public virtual bool ShowsResultOnly(int column) => false;

    // ── clicking on a cell to name it in what is being typed ────────────

    /// <summary>
    /// Whether a name can replace [start, end) of the text being typed: null if not, true if only a column's can.
    /// </summary>
    public virtual bool? FindPick(string text, int start, int end) => null;

    /// <param name="from">The row of the cell being typed in.</param>
    /// <param name="row">The row clicked, or -1 for a column header.</param>
    public virtual GridPick Pick(int from, int row, int column, bool columnOnly) => default;

    /// <summary>Whether a picked name needs a space after this character.</summary>
    public virtual bool NeedsSpaceAfter(char before) => false;

    // ── rows ────────────────────────────────────────────────────────────

    public virtual bool IsBlankRow(int row)
    {
        for (int c = 0; c < ColumnCount; c++)
            if (GetEditText(row, c).Length > 0) return false;
        return true;
    }

    /// <summary>A column that fills itself in, which Tab passes over on the way to a new row; -1 if none.</summary>
    public virtual int SelfFillingColumn => -1;

    /// <summary>A row that was changed and may have to go elsewhere once the user leaves it; -1 if none.</summary>
    public virtual int ChangedRow => -1;

    /// <summary>Puts the changed row in its place. Null if it is there already.</summary>
    public virtual GridMove? Settle(int currentColumn) => null;

    /// <summary>A row just inserted was selected: it may have to go elsewhere once it is left.</summary>
    public virtual void MarkChanged(int row)
    {
    }

    public virtual bool CanInsertRows => false;

    /// <summary>Inserts a row before <paramref name="index"/> and returns its number.</summary>
    public virtual int InsertRow(int index, int currentRow, int currentColumn, IReadOnlyList<string>? values) => index;

    public virtual bool CanDeleteRows => false;

    public virtual GridWarning? DeleteWarning(IReadOnlyList<int> rows) => null;

    /// <summary>Deletes rows, given in the order shown. False if none was taken out.</summary>
    public virtual bool DeleteRows(IReadOnlyList<int> rows, int currentColumn) => false;

    /// <summary>Replaces a whole row. False if that changed nothing.</summary>
    public virtual bool SetRow(int row, IReadOnlyList<string> values, int currentColumn)
    {
        bool changed = false;
        for (int c = 0; c < ColumnCount && c < values.Count; c++)
        {
            if (GetEditText(row, c) == values[c]) continue;
            Write(row, c, values[c]);
            changed = true;
        }
        return changed;
    }

    // ── blocks of cells ─────────────────────────────────────────────────

    /// <summary>Clears the current cell. Returns what to tell the user, if it can't be.</summary>
    public virtual string? Clear(int row, int column)
    {
        Write(row, column, string.Empty);
        return null;
    }

    public virtual string? Clear(IReadOnlyList<int> rows, int left, int right, GridArea area)
    {
        foreach (int row in rows)
            for (int c = left; c <= right; c++)
                Write(row, c, string.Empty);
        return null;
    }

    /// <summary>Whether a column can be filled by dragging.</summary>
    public virtual bool CanFill(int column) => false;

    /// <summary>Copies the cells of the source rows into the others, over and over.</summary>
    public virtual void Fill(IReadOnlyList<int> source, IReadOnlyList<int> through, int left, int right, bool blanksOnly, GridArea area)
    {
    }

    /// <summary>Pastes a block of text. As it is here, what doesn't fit in the grid is left out.</summary>
    public virtual GridPasted? Paste(GridPaste paste)
    {
        int top = Math.Max(0, PositionOf(paste.Row));
        int rows = 0, right = paste.Column;
        for (int i = 0; i < paste.Block.Count && top + i < ShownCount; i++, rows++)
            for (int c = 0; c < paste.Block[i].Length && paste.Column + c < ColumnCount; c++)
            {
                Write(RowShownAt(top + i), paste.Column + c, paste.Block[i][c]);
                right = Math.Max(right, paste.Column + c);
            }
        if (rows == 0) return null;
        var area = new GridArea(paste.Row, paste.Column, RowShownAt(top + rows - 1), right, rows);
        return new GridPasted(paste.Row, area, RowsChanged: false, ReorderedTo: null, Notice: null);
    }

    // ── undo ────────────────────────────────────────────────────────────

    public virtual bool CanUndo => false;
    public virtual bool CanRedo => false;
    public virtual GridUndo? Undo() => null;
    public virtual GridUndo? Redo() => null;
}
