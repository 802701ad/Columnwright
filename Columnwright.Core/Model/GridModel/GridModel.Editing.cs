namespace Columnwright;

// Operations on several cells or whole rows: batches of edits applied to a copy of a workbook (see AiEdits.cs),
// and filling down a column.
public sealed partial class GridModel
{
    /// <summary>A separate table with the same columns, sizes, cell sources, functions, values, validations and charts.</summary>
    internal GridModel Clone()
    {
        var copy = new GridModel { TableName = TableName, External = External };
        copy.BeginUpdate();
        for (int c = 0; c < _columns.Count; c++)
        {
            var column = _columns[c];
            int index = copy.AddColumn(column.Header, _fittedWidths[c]);
            copy.SetColumnWidth(index, column.Width);
            copy.SetColumnFormat(index, column.Format);
            copy.SetColumnRules(index, column.Formula, column.Default);
            if (column.Declined != null) copy.SetDeclinedValidations(index, column.Declined);
        }
        copy.SetSharedFunctionDefinitions(_sharedDefinitions);
        copy.SetFunctionDefinitions(_functionDefinitions);
        copy.SetValueDefinitions(_values);
        copy.SetValidationDefinitions(_validations);
        copy.SetChartDefinitions(_charts);
        for (int r = 0; r < _rows.Count; r++)
        {
            copy.AddRow(_rows[r].ToArray());
            copy.SetRowHeight(r, _rowHeights[r]);
        }
        copy.SetRowOrder(_rowOrder);
        copy.EndUpdate();
        return copy;
    }

    /// <summary>
    /// What a row added next to <paramref name="referenceRow"/> starts with: the formulas of the calculated columns,
    /// and blanks elsewhere. A formula counts as its column's calculation when another row has the same one (or there is
    /// no other row), so the one-off formulas of a summary table are not repeated.
    /// </summary>
    internal string[] NewRowValues(int referenceRow)
    {
        var values = new string[_columns.Count];
        Array.Fill(values, string.Empty);
        if (referenceRow < 0 || referenceRow >= _rows.Count) return values;

        for (int c = 0; c < values.Length; c++)
        {
            if (_columns[c].Formula != null || _columns[c].Default != null) continue; // the column sees to these
            string source = _rows[referenceRow][c];
            if (!FormulaSyntax.IsFormula(source)) continue;
            if (_rows.Count == 1 || _rows.Where((row, r) => r != referenceRow && row[c] == source).Any())
                values[c] = source;
        }
        return values;
    }

    /// <summary>False for the ID column: copying an ID would give two rows the same one.</summary>
    internal bool CanFill(int column) => column != IdColumn && !IsSharedList(column);

    /// <summary>
    /// The rows that filling from <paramref name="fromRow"/> through <paramref name="toRow"/> (above or below it) would
    /// change: those that differ from the source cell and, with <paramref name="blanksOnly"/>, are blank.
    /// </summary>
    internal List<int> FillTargets(int column, int fromRow, int toRow, bool blanksOnly) =>
        FillTargets(column, fromRow,
            Enumerable.Range(Math.Min(fromRow, toRow), Math.Abs(toRow - fromRow) + 1), blanksOnly);

    /// <summary>The same, over the rows given: a sorted or filtered view fills only what it shows.</summary>
    internal List<int> FillTargets(int column, int fromRow, IEnumerable<int> through, bool blanksOnly)
    {
        var rows = new List<int>();
        if (!CanFill(column)) return rows;
        // Filling the gaps means nothing where blank cells already follow the column's formula.
        if (blanksOnly && _columns[column].Formula != null) return rows;

        string source = _rows[fromRow][column];
        foreach (int r in through)
        {
            string old = _rows[r][column];
            if (old != source && (!blanksOnly || string.IsNullOrWhiteSpace(old))) rows.Add(r);
        }
        return rows;
    }

    /// <summary>
    /// Sets many cells of one column. Rows are laid out again and listeners are told once, not cell by cell, so a long
    /// fill stays quick on a large table.
    /// </summary>
    internal void SetColumnCells(int column, IReadOnlyList<(int Row, string Value)> cells)
    {
        int first = int.MaxValue;
        foreach (var (row, value) in cells)
        {
            string text = NormalizeCell(row, column, value);
            if (_rows[row][column] == text) continue;

            Uncount(row);
            _rows[row][column] = text;
            Count(row);
            first = Math.Min(first, row);
        }
        if (first == int.MaxValue) return;

        Touch();
        RaiseStructureChanged(false, first);
        CellChanged?.Invoke(this, new CellChangedEventArgs(first, column)); // one notice that the content changed
    }

    internal void RemoveRow(int row)
    {
        Uncount(row);
        _rows.RemoveAt(row);
        _rowHeights.RemoveAt(row);
        _rowLines.RemoveAt(row);
        _formulaCounts.RemoveAt(row);
        _results.RemoveAt(row);
        _view?.RowRemoved(row);
        Touch(); // every total, rank and neighbour may have changed
        RaiseStructureChanged(false, _formulaCounts.Any(n => n > 0) ? 0 : row);
    }

    /// <summary>True when the row holds nothing apart from its ID, as the unused rows of a new sheet do.</summary>
    internal bool IsBlankRow(int row) => !HasData(row);

    /// <summary>The number of rows up to and including the last one that holds something.</summary>
    internal int UsedRowCount
    {
        get
        {
            int count = _rows.Count;
            while (count > 0 && IsBlankRow(count - 1)) count--;
            return count;
        }
    }
}
