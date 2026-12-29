namespace Columnwright;

/// <summary>Inserting rows, and a row written as text.</summary>
internal static class RowTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Inserting();
        NewValues();
        AsText();
        Filling();
        Editing();
    }

    private static void Editing()
    {
        var source = new TableGridSource();
        source.Model = Sheet(new[] { "Qty", "Net", "Note" },
            new[] { "1", "=Qty * 2", "short" }, new[] { "2", "", "one\ntwo" });
        var m = source.Model;
        Check("row: long text is found in any row", m.HoldsLongText(2), true);
        Check("row: formulas and short text are not long", m.HoldsLongText(0) || m.HoldsLongText(1), false);

        Check("row: edited", source.EditRow(0, new[] { (0, "5"), (2, "a\r\nb") }), true);
        Check("row: cells entered", $"{m.GetCell(0, 0)},{m.GetCell(0, 1)},{m.GetSource(0, 2)}", "5,10,a\nb");
        source.Undo();
        Check("row: one undo takes back all", $"{m.GetSource(0, 0)},{m.GetSource(0, 2)}", "1,short");
        source.Redo();
        Check("row: one redo does it again", $"{m.GetSource(0, 0)},{m.GetSource(0, 2)}", "5,a\nb");
        Check("row: nothing changed", source.EditRow(0, new[] { (0, "5") }), false);
    }

    private static void Filling()
    {
        var m = Sheet(new[] { "Qty", "Net", "ID" },
            new[] { "1", "=Qty * 2", "a" }, new[] { "2", "", "b" }, new[] { "3", "99", "c" },
            new[] { "4", "", "d" }, new[] { "", "", "e" });
        Check("fill: drag overwrites", string.Join(",", m.FillTargets(1, 0, 3, false)), "1,2,3");
        Check("fill: upwards", string.Join(",", m.FillTargets(1, 2, 0, false)), "0,1");
        Check("fill: blanks only keeps typed values", string.Join(",", m.FillTargets(1, 0, m.UsedRowCount - 1, true)), "1,3");
        Check("fill: a row holding only an ID is not data", m.UsedRowCount, 4);
        Check("fill: the ID column is left alone", m.FillTargets(2, 0, 3, false).Count, 0);

        int structure = 0, cell = 0;
        m.StructureChanged += (_, _) => structure++;
        m.CellChanged += (_, _) => cell++;
        m.SetColumnCells(1, new[] { (1, "=Qty * 2"), (3, "=Qty * 2") });
        Check("fill: formulas work on their own rows", Column(m, 1), "2|4|99|8|");
        Check("fill: formula count", m.GetFormulaCount(1), 3);
        Check("fill: listeners told once", $"{structure},{cell}", "1,1");
        m.SetColumnCells(1, new[] { (1, ""), (3, "x\ny") });
        Check("fill: undone, formula count", m.GetFormulaCount(1), 1);
        Check("fill: line count follows", m.GetRowLines(3), 2);
    }

    private static GridModel Sheet(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (var column in columns) model.AddColumn(column);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    private static string Column(GridModel model, int c) =>
        string.Join("|", Enumerable.Range(0, model.RowCount).Select(r => model.GetCell(r, c)));

    private static void Inserting()
    {
        var m = Sheet(new[] { "A", "Total" }, new[] { "1", "=RUNNING_SUM(A)" }, new[] { "2", "=RUNNING_SUM(A)" });
        Check("rows: totals before", Column(m, 1), "1|3");
        m.InsertRow(1, "10", "=RUNNING_SUM(A)");
        Check("rows: inserted in the middle", Column(m, 0), "1|10|2");
        Check("rows: totals follow", Column(m, 1), "1|11|13");
        Check("rows: formula count", m.GetFormulaCount(1), 3);
        m.InsertRow(0, "a\r\nb");
        Check("rows: inserted at the top, lines counted", m.GetRowLines(0), 2);
        m.InsertRow(m.RowCount, "7");
        Check("rows: inserted at the end", m.GetCell(4, 0), "7");
    }

    private static void NewValues()
    {
        var m = Sheet(new[] { "Qty", "Net", "Once" },
            new[] { "1", "=Qty * 2", "=1 + 1" }, new[] { "2", "=Qty * 2", "x" }, new[] { "3", "99", "" });
        Check("rows: a shared formula is carried", string.Join("|", m.NewRowValues(0)), "|=Qty * 2|");
        Check("rows: a typed-over cell carries nothing", string.Join("|", m.NewRowValues(2)), "||");
        Check("rows: no reference row", string.Join("|", m.NewRowValues(-1)), "||");
        var one = Sheet(new[] { "A", "B" }, new[] { "1", "=A" });
        Check("rows: the only row's formula is carried", string.Join("|", one.NewRowValues(0)), "|=A");
    }

    private static void AsText()
    {
        var m = Sheet(new[] { "Item", "Unit price", "Note" });
        var headers = m.Columns.Select(c => c.Header).ToList();
        var values = new[] { "=UPPER(\"a\")", "C:\\x 'q' \"r\"", "one\ntwo" };
        var text = GridTomlSerializer.SerializeRow(headers, values);
        Check("row text: round trip", string.Join("~", GridTomlSerializer.DeserializeRow(text, m)), string.Join("~", values));

        var partial = GridTomlSerializer.DeserializeRow("item = \"Widget\"", m);
        Check("row text: name matched ignoring case", partial[0], "Widget");
        Check("row text: a column left out is null", partial[1], null);

        Check("row text: unknown column", Error(m, "Colour = \"red\""), "This table has no column named 'Colour'.");
        Check("row text: second row refused", Error(m, "Item = \"a\"\n[[rows]]\nItem = \"b\"").StartsWith("Enter the cells of one row"), true);
        Check("row text: error line is the dialog's line", Error(m, "Item = \"a\"\nNote = <<EOT\nx").StartsWith("Line 2:"), true);
        Check("row text: syntax error line", Error(m, "Item = \"a\"\nNote = ").StartsWith("Line 2:"), true);
    }

    private static string Error(GridModel model, string text)
    {
        try
        {
            GridTomlSerializer.DeserializeRow(text, model);
            return "(no error)";
        }
        catch (FormatException ex)
        {
            return ex.Message;
        }
    }
}
