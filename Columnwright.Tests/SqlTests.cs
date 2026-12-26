namespace Columnwright;

/// <summary>SQL(...) formulas: what they show before and after Execute SQL.</summary>
internal static class SqlTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Cells();
        Sample();
        Rules();
        Uses();
    }

    private static void Uses()
    {
        var model = Sheet(new[] { "A" }, new[] { "SQL(\"SELECT 1\") as plain text" });
        Check("uses SQL: not for plain text", model.UsesSql, false);

        model.SetCell(0, 0, "=sql (\"SELECT 1\")");
        Check("uses SQL: a cell formula", model.UsesSql, true);

        model.SetCell(0, 0, "=1");
        Check("uses SQL: not once it is gone", model.UsesSql, false);

        model.SetColumnRules(0, "=SQL(\"SELECT 2\")", null);
        Check("uses SQL: a column formula", model.UsesSql, true);
    }

    private static GridModel Sheet(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (var column in columns) model.AddColumn(column);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    private static string Column(GridModel model, string name)
    {
        int c = model.ResolveColumn(name);
        return string.Join("|", Enumerable.Range(0, model.RowCount).Select(r => model.GetCell(r, c)));
    }

    private static void Cells()
    {
        var m = Sheet(new[] { "Sku", "Qty", "out" }, new[] { "007", "5", "" });
        string Why(string formula) { m.SetCell(0, 2, formula); return m.GetCellError(0, 2) ?? "(no error)"; }
        string Shows(string formula)
        {
            m.SetCell(0, 2, formula);
            SqlExecution.Run(new[] { new TableEntry("T", m) });
            return m.GetCell(0, 2);
        }

        Check("sql: nothing runs by itself", Why("=SQL(\"SELECT ?\", Qty)").StartsWith("Not run yet"), true);
        Check("sql: shows the waiting mark", m.GetCell(0, 2), "#SQL?");
        Check("sql: a number", Shows("=SQL(\"SELECT SUM(Qty) FROM T\")"), "5");
        Check("sql: a parameter", Shows("=SQL(\"SELECT ? * 2\", Qty)"), "10");
        Check("sql: leading zeros stay text", Shows("=SQL(\"SELECT Qty FROM T WHERE Sku = ?\", Sku)"), "5");
        Check("sql: can be calculated with", Shows("=SQL(\"SELECT 2\") * 10 || \"!\""), "20!");
        Check("sql: nothing found is blank", Shows("=SQL(\"SELECT Sku FROM T WHERE Qty > 9\")"), "");
        Check("sql: a query inside a query's value", Shows("=SQL(\"SELECT ? + 1\", SQL(\"SELECT 1\"))"), "2");
        Check("sql: parameter count", Why("=SQL(\"SELECT ?\")").Contains("1 ? parameter"), true);
        Check("sql: a ? in quotes is not one", Shows("=SQL(\"SELECT '?'\")"), "?");
        Check("sql: one statement", Why("=SQL(\"SELECT 1; SELECT 2\")").Contains("one statement"), true);
        Check("sql: bad step", Why("=SQL(\"SELECT 1\" STEP 1.5)").Contains("whole number"), true);

        var other = Sheet(new[] { "Step", "out" }, new[] { "3", "=SQL(\"SELECT ?\", Step STEP Step)" });
        SqlExecution.Run(new[] { new TableEntry("T", other) });
        Check("sql: STEP and a column called Step", other.GetCell(0, 1), "3");
        other.RenameColumn(0, "N");
        Check("sql: rename leaves STEP", other.GetSource(0, 1), "=SQL(\"SELECT ?\", N STEP N)");
        other.SetCell(0, 0, "4");
        Check("sql: a changed value waits again", other.GetCell(0, 1), "#SQL?");
    }

    private static void Sample()
    {
        var tables = SampleTables.Create();
        GridModel In(string name) => tables.First(t => t.Name == name).Model;
        var result = SqlExecution.Run(tables);
        Check("sample: nothing failed", result.Failed, 0);
        Check("sample: sold", Column(In("Stock"), "Sold"), "4|5|6|10");
        Check("sample: available", Column(In("Stock"), "Available"), "8|35|16|80");
        Check("sample: on order", Column(In("Stock"), "OnOrder"), "10|0|0|0");
        Check("sample: reorder", Column(In("Stock"), "Reorder"), "0|0|24|0");
        Check("sample: names", Column(In("Sales"), "Item"), "Gadget|Widget|Sprocket|Flange");
        Check("sample: answers", Column(In("Queries"), "Answer"), "25|F-1|2");
        Check("sample: details", Column(In("Queries"), "Detail"), "|10|Widget, Sprocket");
        Check("sample: cells still hold formulas", In("Stock").IsFormula(0, In("Stock").ResolveColumn("Sold")), true);
    }

    private static void Rules()
    {
        var data = Sheet(new[] { "n", "code" }, new[] { "9", "007" }, new[] { "10", "008" });
        var ask = Sheet(new[] { "q" }, new[] { "" });
        var tables = new[] { new TableEntry("Data", data), new TableEntry("Ask", ask) };
        string Shows(string query)
        {
            ask.SetCell(0, 0, query);
            SqlExecution.Run(tables);
            return ask.GetCellError(0, 0) ?? ask.GetCell(0, 0);
        }

        Check("rules: numbers compare as numbers", Shows("=SQL(\"SELECT COUNT(*) FROM Data WHERE n > ?\", 9)"), "1");
        Check("rules: no deleting", Shows("=SQL(\"DELETE FROM Data\")").Contains("only ask"), true);
        Check("rules: no updating", Shows("=SQL(\"UPDATE Data SET n = 1\")").Contains("only ask"), true);
        Check("rules: no attaching", Shows("=SQL(\"ATTACH 'x.db' AS x\")").Contains("only ask"), true);
        Check("rules: the data is untouched", Column(data, "n"), "9|10");
        Check("rules: one row", Shows("=SQL(\"SELECT n FROM Data\")").Contains("more than one row"), true);
        Check("rules: one column", Shows("=SQL(\"SELECT n, code FROM Data LIMIT 1\")").Contains("one column"), true);
        Check("rules: a bad query says so", Shows("=SQL(\"SELECT * FROM Nowhere\")").Contains("Nowhere"), true);
    }
}