namespace Columnwright;

/// <summary>A grid of texts held in memory, and an example of the least a <see cref="GridSource"/> takes.</summary>
public sealed class MemoryGridSource : GridSource
{
    private readonly List<string> _headers;
    private readonly List<string[]> _rows = new();

    public MemoryGridSource(params string[] headers) => _headers = headers.ToList();

    public override int ColumnCount => _headers.Count;
    public override int RowCount => _rows.Count;
    public override string Header(int column) => _headers[column];
    public override string GetText(int row, int column) => _rows[row][column];

    public override void Write(int row, int column, string text)
    {
        if (_rows[row][column] == text) return;
        _rows[row][column] = text;
        OnCellChanged(row);
    }

    public override bool CanInsertRows => true;

    public override int InsertRow(int index, int currentRow, int currentColumn, IReadOnlyList<string>? values)
    {
        index = Math.Clamp(index, 0, _rows.Count);
        _rows.Insert(index, Enumerable.Range(0, ColumnCount).Select(c => values?.ElementAtOrDefault(c) ?? string.Empty).ToArray());
        OnStructureChanged(new(columnsChanged: false, index));
        return index;
    }

    public override bool CanDeleteRows => true;

    public override bool DeleteRows(IReadOnlyList<int> rows, int currentColumn)
    {
        if (rows.Count == 0) return false;
        foreach (int row in rows.OrderDescending()) _rows.RemoveAt(row);
        OnStructureChanged(new(columnsChanged: false, rows.Min()));
        return true;
    }

    /// <summary>Adds a row at the end.</summary>
    public void AddRow(params string[] values) => InsertRow(_rows.Count, 0, 0, values);
}
