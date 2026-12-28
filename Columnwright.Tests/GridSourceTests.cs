using Columnwright;

/// <summary>What the grid is given by its data: a plain list of texts, and a table.</summary>
internal static class GridSourceTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        var memory = new MemoryGridSource("Name", "Count");
        memory.AddRow("apple", "3");
        var changed = new List<int>();
        memory.CellChanged += changed.Add;
        memory.Write(0, 1, "4");
        memory.Write(0, 1, "4");
        check("grid source: a change is reported once", string.Join(",", changed), "0");
        memory.Paste(new GridPaste(0, 1, 0, 1, new List<string[]> { new[] { "5", "left over" }, new[] { "no row" } }));
        check("grid source: a paste keeps to the grid", $"{memory.RowCount} {memory.GetText(0, 1)}", "1 5");
        memory.InsertRow(1, 0, 0, new[] { "pear" });
        check("grid source: a new row has a cell for each column", memory.GetText(1, 0) + "|" + memory.GetText(1, 1), "pear|");
        check("grid source: no undo unless written", memory.CanUndo, false);

        var table = new TableGridSource();
        var model = new GridModel();
        model.BeginUpdate();
        model.AddColumn("A");
        model.AddColumn("B");
        model.InsertRow(0, new[] { "1", "=A*2" });
        model.EndUpdate();
        table.Model = model;

        int recorded = 0;
        table.Recorded += () => recorded++;
        table.Write(0, 0, "5");
        check("grid source: a table cell shows its result", table.GetText(0, 1), "10");
        check("grid source: and is edited as typed", table.GetEditText(0, 1), "=A*2");
        check("grid source: a formula's kind", table.GetKind(0, 1), GridCellKind.Formula);
        check("grid source: an entry is recorded", recorded, 1);
        var undone = table.Undo();
        check("grid source: undo says where", $"{undone?.Row},{undone?.Column}", "0,0");
        check("grid source: and takes it back", table.GetText(0, 0), "1");

        var pasted = table.Paste(new GridPaste(0, 0, 0, 0, new List<string[]> { new[] { "7" }, new[] { "8" } }));
        check("grid source: a paste adds the rows it needs", $"{table.RowCount} {table.GetText(1, 0)}", "2 8");
        check("grid source: and says which cells", pasted?.Area, new GridArea(0, 0, 1, 0, 2));
        table.Undo();
        check("grid source: all undone at once", $"{table.RowCount} {table.GetText(0, 0)}", "1 1");
    }
}
