namespace Columnwright;

/// <summary>
/// Every place a formula can be is reached by a rename, and by the counts that warn before something is deleted.
/// </summary>
internal static class FormulaPlacesTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        RenameSeenFromAnotherTable();
        WhichTableIsRead();
        ListsOfIds();
        OwnTable();
        Values();
        Uses();
        Speed();
    }

    private static KeyValuePair<string, string>[] Named(params (string Name, string Text)[] entries) =>
        entries.Select(e => new KeyValuePair<string, string>(e.Name, e.Text)).ToArray();

    private static GridModel Sheet(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (var column in columns) model.AddColumn(column);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    /// <summary>Orders reads the Price of Products from every place that can hold a formula.</summary>
    private static (GridModel Products, GridModel Orders) Shop()
    {
        var products = Sheet(new[] { "Name", "Price", "ID" }, new[] { "Widget", "10", "p1" });
        var orders = Sheet(new[] { "Product", "Cell", "Column", "Start", "ID" },
            new[] { "", "", "", "", "o0" }, new[] { "p1", "=LookupByID(Product).Price", "", "", "o1" });
        orders.SetColumnRules(2, "=LookupByID(Product).Price * 2", null);
        orders.SetColumnRules(3, null, "=LookupByID(Product).Price * 3");
        orders.SetValueDefinitions(Named(("Total", "COLUMN_SUM(LookupByID(Product).Price)")));
        orders.SetValidationDefinitions(Named(("Has a price", "Product = \"\" OR LookupByID(Product).Price > 0")));
        orders.SetFunctionDefinitions(Named(("PriceOf", "x => LookupByID(x).Price")));
        new TableLinks().SetTables(new[] { products, orders });
        return (products, orders);
    }

    private static string Failures(GridModel model) =>
        string.Join("; ", model.GetValidationReport().Failures.Select(f => f.Describe()));

    private static void RenameSeenFromAnotherTable()
    {
        var (products, orders) = Shop();
        Check("places: validation met before", Failures(orders), "");
        products.RenameColumn(1, "Unit cost");

        Check("places: rename, cell", orders.GetSource(1, 1), "=LookupByID(Product).[Unit cost]");
        Check("places: rename, column formula", orders.Columns[2].Formula, "=LookupByID(Product).[Unit cost] * 2");
        Check("places: rename, default", orders.Columns[3].Default, "=LookupByID(Product).[Unit cost] * 3");
        Check("places: rename, value", orders.ValueDefinitions[0].Value, "COLUMN_SUM(LookupByID(Product).[Unit cost])");
        Check("places: rename, validation", orders.ValidationDefinitions[0].Value,
            "Product = \"\" OR LookupByID(Product).[Unit cost] > 0");
        Check("places: rename, function", orders.FunctionDefinitions[0].Value, "x => LookupByID(x).[Unit cost]");

        Check("places: validation still met", Failures(orders), "");
        orders.SetCell(1, 1, "=PriceOf(Product)");
        Check("places: function still works", orders.GetCell(1, 1), "10");
        Check("places: default still works", orders.EvaluateDefault(1, 3, orders.Columns[3].Default!), "30");
        Check("places: column formula still works", orders.GetCell(1, 2), "20");
        products.SetCell(0, 1, "0");
        Check("places: validation is really checked", Failures(orders), "Has a price: row 2");
    }

    // When two tables have a column of the name, the IDs tell which is read. A function has only the names of its
    // parameters, so it is left alone.
    private static void WhichTableIsRead()
    {
        var (products, orders) = Shop();
        var services = Sheet(new[] { "Name", "Price", "ID" }, new[] { "Repair", "50", "s1" });
        new TableLinks().SetTables(new[] { products, services, orders });
        orders.SetFunctionDefinitions(Named(("PriceOf", "x => LookupByID(x).Price"), ("Widget", "() => LookupByID(\"p1\").Price")));

        services.RenameColumn(1, "Fee");
        Check("places: another table's column, default", orders.Columns[3].Default, "=LookupByID(Product).Price * 3");
        Check("places: another table's column, validation", orders.ValidationDefinitions[0].Value.Contains(".Price"), true);

        services.RenameColumn(1, "Price");
        products.RenameColumn(1, "Cost");
        Check("places: same name twice, column formula", orders.Columns[2].Formula, "=LookupByID(Product).Cost * 2");
        Check("places: same name twice, default", orders.Columns[3].Default, "=LookupByID(Product).Cost * 3");
        Check("places: same name twice, validation", orders.ValidationDefinitions[0].Value.Contains(".Cost"), true);
        Check("places: same name twice, function", orders.FunctionDefinitions[0].Value, "x => LookupByID(x).Price");
        Check("places: same name twice, function with an ID", orders.FunctionDefinitions[1].Value, "() => LookupByID(\"p1\").Cost");
    }

    private static void ListsOfIds()
    {
        var orders = Sheet(new[] { "Amount", "ID" }, new[] { "3", "o1" }, new[] { "4", "o2" });
        var other = Sheet(new[] { "Amount" }, new[] { "1" });
        var customers = Sheet(new[] { "Orders", "Total" }, new[] { "o1, o2", "=SumByID(Orders).Amount" });
        new TableLinks().SetTables(new[] { orders, other, customers });
        Check("places: a list of IDs before", customers.GetCell(0, 1), "7");
        orders.RenameColumn(0, "Value");
        Check("places: a list of IDs", customers.GetSource(0, 1), "=SumByID(Orders).Value");
        Check("places: a list of IDs still works", customers.GetCell(0, 1), "7");
    }

    private static void OwnTable()
    {
        var m = Sheet(new[] { "A", "B", "C", "ID" }, new[] { "1", "=A + LookupByID(ID).A", "", "r1" });
        m.SetColumnRules(2, null, "=A * 2");
        m.SetValueDefinitions(Named(("Sum", "COLUMN_SUM(A)")));
        m.SetValidationDefinitions(Named(("Positive", "=A > 0 AND LookupByID(ID).A > 0")));
        m.SetFunctionDefinitions(Named(("Twice", "A => A * 2"), ("Read", "id => LookupByID(id).A")));

        m.RenameColumn(0, "First");
        Check("places: own table, cell", m.GetSource(0, 1), "=First + LookupByID(ID).First");
        Check("places: own table, default", m.Columns[2].Default, "=First * 2");
        Check("places: own table, value", m.ValueDefinitions[0].Value, "COLUMN_SUM(First)");
        Check("places: own table, validation", m.ValidationDefinitions[0].Value, "=First > 0 AND LookupByID(ID).First > 0");
        Check("places: a parameter is not a column", m.FunctionDefinitions[1].Value, "A => A * 2");
        Check("places: own table, function", m.FunctionDefinitions[0].Value, "id => LookupByID(id).First");
        Check("places: own table, still right", m.GetCell(0, 1), "2");
        Check("places: own table, still met", Failures(m), "");
    }

    private static void Values()
    {
        var m = Sheet(new[] { "A", "B" }, new[] { "1", "" });
        m.SetColumnRules(1, null, "=Rate * 2");
        m.SetValueDefinitions(Named(("Rate", "5")));
        m.SetFunctionDefinitions(Named(("Plain", "Rate => Rate + 1")));
        Check("places: a value used by a default is counted", m.CountReferencesToValue("Rate"), 1);
        m.DefineValue("Factor", "5", existing: "Rate");
        Check("places: value rename, default", m.Columns[1].Default, "=Factor * 2");
        Check("places: value rename, not a parameter", m.FunctionDefinitions[0].Value, "Rate => Rate + 1");

        // Names that differ in nothing are kept as they were loaded, each with its own formula.
        m.SetValueDefinitions(Named(("Twin", "COLUMN_SUM(A)"), ("Twin", "COLUMN_MAX(A)")));
        m.RenameColumn(0, "Z");
        Check("places: values of the same name", string.Join("|", m.ValueDefinitions.Select(v => v.Value)), "COLUMN_SUM(Z)|COLUMN_MAX(Z)");
    }

    private static void Uses()
    {
        var (products, orders) = Shop();
        Check("uses: from another table", products.CountUsesOf(1), new ColumnUses(0, 0, 0, 0, 0, OtherTables: 6));
        Check("uses: a column nobody reads", products.CountUsesOf(0).Any, false);
        Check("uses: in its own table", orders.CountUsesOf(0), new ColumnUses(Cells: 2, Rules: 1, Values: 1, Validations: 1, Functions: 0, OtherTables: 0));

        var m = Sheet(new[] { "A", "Running", "ID" }, new[] { "1", "", "r1" }, new[] { "2", "", "r2" });
        m.SetColumnRules(1, "=A + IFERROR(LAG(Running), 0)", null);
        m.SetFunctionDefinitions(Named(("Read", "id => LookupByID(id).A")));
        Check("uses: cells that follow a column formula", m.CountUsesOf(0), new ColumnUses(2, 0, 0, 0, 1, 0));
        Check("uses: a column's own formula goes with it", m.CountUsesOf(1).Any, false);

        var empty = Sheet(new[] { "A", "B" });
        empty.SetColumnRules(1, "=A * 2", null);
        Check("uses: a column formula without rows", empty.CountUsesOf(0), new ColumnUses(0, 1, 0, 0, 0, 0));
    }

    private static void Speed()
    {
        var products = Sheet(new[] { "Price", "ID" }, new[] { "10", "p1" });
        var orders = Sheet(new[] { "Product", "Cost", "Twice" });
        orders.BeginUpdate();
        for (int i = 0; i < 50_000; i++) orders.AddRow("p1", "=LookupByID(Product).Price", "=Cost * 2");
        orders.EndUpdate();
        new TableLinks().SetTables(new[] { products, orders });

        var watch = System.Diagnostics.Stopwatch.StartNew();
        products.RenameColumn(0, "Fee");
        long lookups = watch.ElapsedMilliseconds;
        watch.Restart();
        orders.RenameColumn(1, "Amount");
        long own = watch.ElapsedMilliseconds;
        watch.Restart();
        int uses = products.CountUsesOf(0).OtherTables;
        Console.WriteLine($"  50,000 rows: rename in lookups {lookups} ms, rename in formulas {own} ms, count uses {watch.ElapsedMilliseconds} ms");
        Check("places: every row is renamed", $"{orders.GetSource(49_999, 1)} {orders.GetSource(49_999, 2)} {uses}",
            "=LookupByID(Product).Fee =Amount * 2 50000");
    }
}
