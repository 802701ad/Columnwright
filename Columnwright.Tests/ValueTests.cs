namespace Columnwright;

/// <summary>Named values: formulas that belong to a table rather than to a row.</summary>
internal static class ValueTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Basics();
        Loops();
        Lookups();
        Queries();
        Editing();
        Persistence();
        Sample();
    }

    private static void Sample()
    {
        var tables = SampleTables.Create();
        SqlExecution.Run(tables);
        var invoice = tables.First(t => t.Name == "Invoice").Model;
        Check("sample: no value is in error", string.Join("; ", invoice.GetValueResults().Where(v => v.Error != null).Select(v => v.Name + ": " + v.Error)), "");
        Check("sample: subtotal", Value(invoice, "Subtotal"), "449.8");
        Check("sample: amount due", Value(invoice, "Amount due"), "568.25");
        Check("sample: rate from the other table", Value(invoice, "VAT rate"), "0.23");
        Check("sample: query", Value(invoice, "Units sold"), "25");
        Check("sample: validation met", invoice.GetValidationReport().Failures.Count, 0);
    }

    private static GridModel Sheet(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (var column in columns) model.AddColumn(column);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    private static GridModel Sales() => Sheet(new[] { "Amount", "Share" },
        new[] { "10", "=Amount / Subtotal" }, new[] { "30", "=Amount / Subtotal" });

    private static void Set(GridModel model, params (string Name, string Formula)[] values) =>
        model.SetValueDefinitions(values.Select(v => new KeyValuePair<string, string>(v.Name, v.Formula)));

    private static string Value(GridModel model, string name) => model.EvaluateValue(name).ToDisplay();

    private static string Why(GridModel model, string name) => model.EvaluateValue(name).Detail ?? "(no error)";

    private static string Column(GridModel model, int c) =>
        string.Join("|", Enumerable.Range(0, model.RowCount).Select(r => model.GetCell(r, c)));

    private static void Basics()
    {
        var m = Sales();
        Check("values: a column of the name is missing before", m.GetCell(0, 1), "#NAME?");
        Set(m, ("Total", "Subtotal + Tax"), ("Tax", "Subtotal * Rate"), ("Rate", "0.5"), ("Subtotal", "=COLUMN_SUM(Amount)"));

        Check("values: a total", Value(m, "Subtotal"), "40");
        Check("values: using each other, in any order", Value(m, "Total"), "60");
        Check("values: names ignore capitals", Value(m, "total"), "60");
        Check("values: used by rows", Column(m, 1), "0.25|0.75");

        m.SetCell(1, 0, "90");
        Check("values: recalculated after an edit", Value(m, "Total"), "150");
        Check("values: rows that use one follow", Column(m, 1), "0.1|0.9");

        Set(m, ("Subtotal", "200"));
        Check("values: rows follow a changed value", Column(m, 1), "0.05|0.45");

        Set(m, ("v", "Amount * 2"));
        Check("values: a bare column is refused", Why(m, "v").Contains("COLUMN_SUM(Amount)"), true);
        Set(m, ("v", "RUNNING_SUM(Amount)"));
        Check("values: a per-row analytic is refused", m.EvaluateValue("v").IsError, true);
        Set(m, ("v", "COLUMN_SUM(Amount BY Amount)"));
        Check("values: BY is refused", Why(m, "v").Contains("BY"), true);
        Set(m, ("v", "COLUMN_SUM(Amount * Rate) + ROW_COUNT()"), ("Rate", "10"));
        Check("values: a value inside a total", Value(m, "v"), "1002");

        var empty = Sheet(new[] { "Amount" });
        Set(empty, ("s", "COLUMN_SUM(Amount)"), ("n", "ROW_COUNT()"), ("a", "COLUMN_AVG(Amount)"));
        Check("values: no rows, sum", Value(empty, "s"), "0");
        Check("values: no rows, count", Value(empty, "n"), "0");
        Check("values: no rows, average", Value(empty, "a"), "");

        var problems = m.SetValueDefinitions(new[] { new KeyValuePair<string, string>("bad", "1 +") });
        Check("values: a syntax error is reported", problems.Count, 1);
        Check("values: and kept", m.ValueDefinitions.Count, 1);

        Set(m, ("Amount", "1"), ("Subtotal", "1"));
        Check("values: a column of the same name wins", m.GetCell(0, 1), "10");
        Check("values: and the value says so", m.GetValueResults().First(v => v.Name == "Amount").Warning != null, true);

        var limited = Sales();
        Set(limited, ("Limit", "25"), ("Subtotal", "COLUMN_SUM(Amount)"));
        limited.SetValidationDefinitions(new[] { new KeyValuePair<string, string>("under", "Subtotal <= Limit") });
        var report = limited.GetValidationReport();
        Check("values: a validation about values only is checked once", report.Failures.Count == 1 && report.FailingRows.Count == 0, true);
        Set(limited, ("Limit", "100"), ("Subtotal", "COLUMN_SUM(Amount)"));
        Check("values: validations follow a changed value", limited.GetValidationReport().Failures.Count, 0);
    }

    private static void Loops()
    {
        var m = Sales();
        Set(m, ("a", "b + 1"), ("b", "a + 1"));
        Check("loop: between values", Value(m, "a"), "#CYCLE!");

        Set(m, ("a", "IFERROR(b, 0)"), ("b", "a"));
        Check("loop: the same whichever is asked first (a)", Value(m, "a"), "#CYCLE!");
        Check("loop: the same whichever is asked first (b)", Value(m, "b"), "#CYCLE!");

        Set(m, ("Subtotal", "COLUMN_SUM(Share)"));
        Check("loop: through a column, value first", Value(m, "Subtotal"), "#CYCLE!");
        Set(m, ("Subtotal", "COLUMN_SUM(Share)"));
        Check("loop: through a column, cell first", m.GetCell(0, 1), "#CYCLE!");
        Check("loop: and then the value", Value(m, "Subtotal"), "#CYCLE!");

        Set(m, Enumerable.Range(0, 2000).Select(i => ($"v{i}", $"v{i + 1}")).Append(("v2000", "1")).ToArray());
        Check("loop: a very long chain fails without crashing", m.EvaluateValue("v0").IsError, true);
    }

    private static void Lookups()
    {
        var products = Sheet(new[] { "Price", "ID" }, new[] { "4", "p1" }, new[] { "6", "p2" });
        var orders = Sheet(new[] { "Product", "Qty" }, new[] { "p1", "2" }, new[] { "p2", "3" });
        new TableLinks().SetTables(new[] { products, orders });

        Set(orders, ("First price", "LookupByID(\"p1\").Price"),
            ("Cost", "COLUMN_SUM(LookupByID(Product).Price * Qty)"));
        Check("lookup: in a value", Value(orders, "First price"), "4");
        Check("lookup: inside a total", Value(orders, "Cost"), "26");

        products.SetCell(0, 0, "5");
        Check("lookup: follows the other table", Value(orders, "Cost"), "28");

        products.RenameColumn(0, "Unit price");
        Check("lookup: a rename rewrites values", orders.ValueDefinitions.First(v => v.Key == "Cost").Value,
            "COLUMN_SUM(LookupByID(Product).[Unit price] * Qty)");
        Check("lookup: and they still work", Value(orders, "Cost"), "28");
    }

    private static void Queries()
    {
        var sales = Sheet(new[] { "Amount" }, new[] { "10" }, new[] { "30" });
        var other = Sheet(new[] { "Target", "Over" }, new[] { "25", "=Target > Big" });
        Set(other, ("Big", "SQL(\"SELECT COUNT(*) FROM Sales WHERE Amount > ?\", Cut)"), ("Cut", "20"));

        Check("sql: a value waits", Value(other, "Big"), "#SQL?");
        Check("sql: which is not an error", string.Join(" ", other.GetValueResults().Select(v => $"{v.Name} {v.Waiting}")), "Big True Cut False");
        var tables = new[] { new TableEntry("Sales", sales), new TableEntry("Other", other) };
        var result = SqlExecution.Run(tables);
        Check("sql: a value is run", result.Queries, 1);
        Check("sql: its answer", Value(other, "Big"), "1");
        Check("sql: rows using it", other.GetCell(0, 1), "1");

        Set(other, ("Big", "SQL(\"SELECT SUM(Amount) FROM Sales\") + Extra"),
            ("Extra", "SQL(\"SELECT 2\" STEP 2)"));
        SqlExecution.Run(tables);
        Check("sql: values with steps", Value(other, "Big"), "42");
    }

    private static void Editing()
    {
        var m = Sales();
        Set(m, ("Subtotal", "COLUMN_SUM(Amount)"), ("Double", "Subtotal * 2"));

        m.RenameColumn(0, "Net amount");
        Check("edit: column rename rewrites values", m.ValueDefinitions.First(v => v.Key == "Subtotal").Value, "COLUMN_SUM([Net amount])");
        Check("edit: still right", Value(m, "Double"), "80");

        m.DefineValue("Sum of net", "COLUMN_SUM([Net amount])", existing: "Subtotal");
        Check("edit: value rename rewrites cells", m.GetSource(0, 1), "=[Net amount] / [Sum of net]");
        Check("edit: value rename rewrites values", m.ValueDefinitions.First(v => v.Key == "Double").Value, "[Sum of net] * 2");
        Check("edit: still right after", Column(m, 1), "0.25|0.75");
        Check("edit: references counted", m.CountReferencesToValue("Sum of net"), 3);
        Check("edit: column references counted", m.CountUsesOf(0).Values, 1);

        m.RemoveValue("Sum of net");
        Check("edit: removed", m.GetCell(0, 1), "#NAME?");

        Check("edit: a column name is refused", m.CheckValueName("net AMOUNT", null) != null, true);
        Check("edit: a duplicate is refused", m.CheckValueName("double", null) != null, true);
        Check("edit: keeping its own name is fine", m.CheckValueName("double", "Double"), null);
    }

    private static void Persistence()
    {
        var m = Sales();
        Set(m, ("Subtotal", "COLUMN_SUM(Amount)"), ("Label", "\"all\""));

        var back = GridTomlSerializer.Deserialize(GridTomlSerializer.Serialize(m));
        Check("save: text view round trip", back.ValueDefinitions.SequenceEqual(m.ValueDefinitions), true);
        Check("save: text view result", Value(back, "Subtotal"), "40");

        string dir = Path.Combine(Path.GetTempPath(), "ColumnwrightTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach (string name in new[] { "v.xlrs", "v.xlrz" })
            {
                string path = Path.Combine(dir, name);
                var tables = new[] { new TableEntry("Sales", m) };
                if (name.EndsWith("xlrs"))
                    SqliteTableStore.Save(path, tables, overwriteTarget: true);
                else
                    TomlArchiveStore.Save(path, tables);
                var loaded = (name.EndsWith("xlrs") ? SqliteTableStore.Load(path) : TomlArchiveStore.Load(path))[0].Model;
                Check($"save: {name} values", loaded.ValueDefinitions.SequenceEqual(m.ValueDefinitions), true);
                Check($"save: {name} cells use them", Column(loaded, 1), "0.25|0.75");
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best-effort cleanup */ }
        }
    }
}
