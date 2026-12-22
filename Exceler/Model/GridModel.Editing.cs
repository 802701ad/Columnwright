namespace Exceler;

// Operations used when a batch of edits is applied to a copy of a workbook (see Data/AiEdits.cs).
public sealed partial class GridModel
{
    /// <summary>A separate table with the same columns, sizes, cell sources, functions, values and rules.</summary>
    internal GridModel Clone()
    {
        var copy = new GridModel();
        copy.BeginUpdate();
        foreach (var column in _columns)
            copy.AddColumn(column.Header, column.Width);
        copy.SetSharedFunctionDefinitions(_sharedDefinitions);
        copy.SetFunctionDefinitions(_functionDefinitions);
        copy.SetValueDefinitions(_values);
        copy.SetValidationDefinitions(_validations);
        for (int r = 0; r < _rows.Count; r++)
        {
            copy.AddRow(_rows[r].ToArray());
            copy.SetRowHeight(r, _rowHeights[r]);
        }
        copy.EndUpdate();
        return copy;
    }

    internal void RemoveRow(int row)
    {
        var cells = _rows[row];
        for (int c = 0; c < cells.Count; c++)
            if (FormulaSyntax.IsFormula(cells[c])) _columnFormulaCounts[c]--;

        _rows.RemoveAt(row);
        _rowHeights.RemoveAt(row);
        _rowLines.RemoveAt(row);
        _formulaCounts.RemoveAt(row);
        _results.RemoveAt(row);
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
