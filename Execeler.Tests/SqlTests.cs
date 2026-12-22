namespace Exceler;

/// <summary>SQL(...) statements: what a cell holds, and what running them does.</summary>
internal static class SqlTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Cells();
        Sample();
        Rules();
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
        SqlStatement? Statement(string formula) { m.SetCell(0, 2, formula); return m.GetSqlStatement(0, 2); }
        string Why(string formula) { m.SetCell(0, 2, formula); return m.GetCellError(0, 2) ?? "(no error)"; }

        var s = Statement("=SQL(\"UPDATE t SET q = ? WHERE k = ?\", Qty, Sku STEP 2)")!;
        Check("sql: step", s.Step, 2);
        Check("sql: a number parameter", s.Parameters[0], 5L);
        Check("sql: leading zeros stay text", s.Parameters[1], "007");
        Check("sql: preview", m.GetCell(0, 2), "SQL step 2: UPDATE t SET q = ? WHERE k = ?  [5, '007']");
        Check("sql: default step", Statement("=SQL(\"DELETE FROM t\")")!.Step, 1);
        Check("sql: IF false gives none", Statement("=IF(Qty > 9, SQL(\"DELETE FROM t\"), \"\")"), null);
        Check("sql: parameter count", Why("=SQL(\"DELETE FROM t WHERE a = ?\")").Contains("1 ? parameter"), true);
        Check("sql: a ? in quotes is not one", Why("=SQL(\"DELETE FROM t WHERE a = '?'\")"), "(no error)");
        Check("sql: one statement", Why("=SQL(\"DELETE FROM t; DELETE FROM u\")").Contains("one statement"), true);
        Check("sql: cannot be calculated with", Why("=SQL(\"DELETE FROM t\") || \"x\"").Contains("cannot be calculated"), true);
        Check("sql: bad step", Why("=SQL(\"DELETE FROM t\" STEP 1.5)").Contains("whole number"), true);
        Check("sql: a column called Step", Why("=SQL(\"DELETE FROM t WHERE a = ?\", Qty) "), "(no error)");

        var other = Sheet(new[] { "Step", "out", "copy" }, new[] { "3", "=SQL(\"DELETE FROM t WHERE a = ?\", Step STEP Step)", "=out" });
        Check("sql: STEP and a column called Step", other.GetSqlStatement(0, 1)?.Step, 3);
        Check("sql: a reference is only text", other.GetSqlStatement(0, 2), null);
        other.RenameColumn(0, "N");
        Check("sql: rename leaves STEP", other.GetSource(0, 1), "=SQL(\"DELETE FROM t WHERE a = ?\", N STEP N)");
    }

    private static void Sample()
    {
        var tables = SampleTables.Create();
        GridModel In(IReadOnlyList<TableEntry> all, string name) => all.First(t => t.Name == name).Model;
        Check("sample: nothing to reorder yet", Column(In(tables, "Stock"), "Reorder"), "0|0|0|0");

        var result = SqlExecution.Run(tables);
        var stock = In(result.Tables, "Stock");
        var reorders = In(result.Tables, "Reorders");
        Check("sample: changed tables", string.Join(",", result.ChangedTables), "Stock,Sales,Reorders");
        Check("sample: step 1 took stock", Column(stock, "OnHand"), "8|40|16|80");
        Check("sample: step 2 saw the new stock", Column(reorders, "Sku"), "F-1|W-1|S-1");
        Check("sample: order quantities", Column(reorders, "Qty"), "30|12|24");
        Check("sample: new rows get the column formula", Column(reorders, "Size"), "large|small|large");
        Check("sample: on order", Column(stock, "OnOrder"), "12|0|24|0");
        Check("sample: step 3", Column(In(result.Tables, "Sales"), "Status"), "shipped|shipped|shipped|shipped");
        Check("sample: formulas are still formulas", stock.IsFormula(0, stock.ResolveColumn("Reorder")), true);
        Check("sample: originals untouched", Column(In(tables, "Stock"), "OnHand"), "12|40|22|90");
        Check("sample: nothing left to run", SqlExecution.HasStatements(result.Tables), false);
    }

    private static void Rules()
    {
        TableEntry Data() => new("Data", Sheet(new[] { "n", "code", "double" },
            new[] { "9", "007", "=n * 2" }, new[] { "10", "008", "=n * 2" }));
        TableEntry Run(string statement) => new("Run", Sheet(new[] { "go" }, new[] { statement }));
        string Fails(string statement)
        {
            try { SqlExecution.Run(new[] { Data(), Run(statement) }); return "(ran)"; }
            catch (SqlExecutionException ex) { return ex.Message; }
        }
        GridModel After(string statement) => SqlExecution.Run(new[] { Data(), Run(statement) }).Tables[0].Model;

        Check("rules: numbers compare as numbers", Column(After("=SQL(\"DELETE FROM Data WHERE n > ?\", 9)"), "n"), "9");
        Check("rules: codes stay text", Column(After("=SQL(\"UPDATE Data SET n = 1 WHERE code = ?\", \"007\")"), "n"), "1|10");
        Check("rules: results recalculate", Column(After("=SQL(\"UPDATE Data SET n = n + 1\")"), "double"), "20|22");
        Check("rules: formula results can be read", Column(After("=SQL(\"UPDATE Data SET n = double\")"), "n"), "18|20");
        Check("rules: delete everything", After("=SQL(\"DELETE FROM Data\")").RowCount, 0);
        Check("rules: text starting with = is not a formula", Column(After("=SQL(\"UPDATE Data SET code = '=x'\")"), "code"), "=x|=x");
        Check("rules: formula not overwritten", Fails("=SQL(\"UPDATE Data SET double = 1\")").Contains("overwrite a formula"), true);
        Check("rules: nor given to a new row", Fails("=SQL(\"INSERT INTO Data (n, double) VALUES (1, 1)\")").Contains("calculated column"), true);
        Check("rules: no dropping", Fails("=SQL(\"DROP TABLE Data\")").Contains("Only statements"), true);
        Check("rules: no attaching", Fails("=SQL(\"ATTACH 'x.db' AS x\")").Contains("Only statements"), true);
        Check("rules: a bad statement says so", Fails("=SQL(\"DELETE FROM Nowhere\")").Contains("Nowhere"), true);
    }
}
