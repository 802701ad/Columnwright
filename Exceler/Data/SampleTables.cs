namespace Exceler;

/// <summary>
/// The example tables of the demo database. Each one shows a family of formulas at work on a small table, with notes
/// beside the cells that explain what to look at. They are ordinary tables: change anything, or delete them.
/// </summary>
internal static class SampleTables
{
    public static List<TableEntry> Create() => new()
    {
        new TableEntry("Formulas", Formulas()),
        new TableEntry("Analytics", Analytics()),
        new TableEntry("Custom functions", CustomFunctions()),
        new TableEntry("Function reference", FunctionReference()),
    };

    /// <summary>The number of cells that are meant to show an error, per table, so a test can tell them from mistakes.</summary>
    public static int IntendedErrorCells(string tableName) => tableName == "Formulas" ? 4 : 0;

    // ── Formulas: calculated columns that read other columns of the same row ──

    private static GridModel Formulas()
    {
        var model = NewModel("Item", "Qty", "Unit price", "Net", "VAT", "Gross", "Size", "Code", "Net or 0", "Notes");

        static string[] Order(string item, string qty, string price, string notes = "", string? net = null) => new[]
        {
            item, qty, price,
            net ?? "=Qty * [Unit price]",
            "=ROUND(Net * 0.23, 2)",
            "=Net + VAT",
            "=IF(Gross >= 100, \"large\", \"small\")",
            "=UPPER(LEFT(Item, 3)) & \"-\" & Qty",
            "=IFERROR(Net, 0)",
            notes
        };

        model.BeginUpdate();
        model.AddRow(Order("Widget", "3", "9.99", "Hover over or select a blue cell to see its formula. Item, Qty and Unit price are plain values."));
        model.AddRow(Order("Gadget", "12", "24.50", "A formula starts with = and names other columns of the same row. Net is =Qty * [Unit price]."));
        model.AddRow(Order("Sprocket", "5", "7.25", "Put [square brackets] around a column name that contains a space, like [Unit price]."));
        model.AddRow(Order("Flange", "40", "1.80", "Functions work on values: ROUND, IF, UPPER, LEFT... Type =ROUND( in a cell and the usage appears below."));
        model.AddRow(Order("Bracket", "7", "15.00"));
        model.AddRow(Order("Gasket", "", "3.40", "Qty is blank here. A blank counts as 0 in arithmetic."));
        model.AddRow(Order("Valve", "2", "89.90"));
        model.AddRow(Order("Bearing", "10", "12.75"));
        model.AddRow(Order("Custom order", "1", "500", "Net is typed over with a plain number. A column can mix formulas and values.", net: "500.00"));
        model.AddRow(Order("Cable", "n/a", "3.20", "Text where a number is needed gives #VALUE!. Select the cell to read why. Net or 0 recovers with IFERROR."));
        model.AddRow(Order("Escape demo", "1", "1", "==1 + 1 is shown as text because the cell starts with == (that is how to type a literal =)."));
        model.EndUpdate();
        return model;
    }

    // ── Analytics: functions that look at other rows ──

    private static GridModel Analytics()
    {
        var model = NewModel("Date", "Region", "Amount", "Running total", "Running by region", "Previous", "Change",
            "Share %", "Rank in region", "3-row average", "Nth in region", "Notes");

        string[] notes =
        {
            "Analytic functions look at other rows. Running total is =RUNNING_SUM(Amount).",
            "BY Region restarts a calculation for each region: =RUNNING_SUM(Amount BY Region).",
            "LAG(Amount) is the previous row's Amount (blank on the first row), so Change is Amount minus the previous Amount.",
            "RANK(Amount BY Region): 1 is the largest in the region, and ties share a rank.",
            "MOVING_AVG(Amount, 3) averages this row and the two before it.",
            "COLUMN_SUM(Amount) is the total of the whole column, so Share % is Amount / total.",
        };

        (string Date, string Region, string Amount)[] ledger =
        {
            ("2025-01-03", "East", "120"), ("2025-01-04", "West", "85"), ("2025-01-06", "North", "40"),
            ("2025-01-07", "East", "150"), ("2025-01-09", "West", "60"), ("2025-01-10", "East", "95"),
            ("2025-01-13", "North", "130"), ("2025-01-14", "West", "110"), ("2025-01-15", "East", "70"),
            ("2025-01-17", "North", "55"), ("2025-01-20", "West", "90"), ("2025-01-21", "East", "160"),
            ("2025-01-22", "North", "75"), ("2025-01-24", "West", "45"), ("2025-01-27", "East", "100"),
            ("2025-01-28", "North", "120"), ("2025-01-30", "West", "135"), ("2025-01-31", "East", "80"),
        };

        model.BeginUpdate();
        for (int i = 0; i < ledger.Length; i++)
        {
            var (date, region, amount) = ledger[i];
            model.AddRow(
                date, region, amount,
                "=RUNNING_SUM(Amount)",
                "=RUNNING_SUM(Amount BY Region)",
                "=LAG(Amount)",
                "=Amount - LAG(Amount, 1, Amount)",
                "=ROUND(Amount / COLUMN_SUM(Amount) * 100, 1)",
                "=RANK(Amount BY Region)",
                "=ROUND(MOVING_AVG(Amount, 3), 1)",
                "=ROW_NUMBER(BY Region)",
                i < notes.Length ? notes[i] : "");
        }
        model.EndUpdate();
        return model;
    }

    // ── Custom functions: defined once for the table, then used like any other function ──

    private static GridModel CustomFunctions()
    {
        var model = NewModel("Product", "Cost", "Price", "Margin %", "Tier", "Price with VAT", "Notes");

        (string Product, string Cost, string Price, string Note)[] products =
        {
            ("Widget", "4.20", "9.99", "Margin, Tier and WithVat are custom functions defined for this table."),
            ("Gadget", "15.00", "24.50", "Open the TOML view to see them in the [functions] section, where you can edit them or add your own."),
            ("Sprocket", "3.10", "7.25", "A definition reads: parameters => expression. For example: price, cost => (price - cost) / price"),
            ("Flange", "1.10", "1.80", "A function body can only use its own parameters (price, cost), and may call other functions."),
            ("Bracket", "9.50", "15.00", ""),
            ("Valve", "60.00", "89.90", ""),
            ("Bearing", "7.50", "12.75", ""),
        };

        model.BeginUpdate();
        foreach (var (product, cost, price, note) in products)
            model.AddRow(product, cost, price,
                "=ROUND(Margin(Price, Cost) * 100, 1)",
                "=Tier(Margin(Price, Cost))",
                "=WithVat(Price)",
                note);
        model.EndUpdate();

        model.SetFunctionDefinitions(new[]
        {
            new KeyValuePair<string, string>("Margin", "price, cost => (price - cost) / price"),
            new KeyValuePair<string, string>("Tier", "margin => IF(margin >= 0.4, \"high\", IF(margin >= 0.25, \"medium\", \"low\"))"),
            new KeyValuePair<string, string>("WithVat", "price => ROUND(price * 1.23, 2)"),
        });
        return model;
    }

    // ── Function reference: generated from the catalog, so it always matches the program ──

    private static GridModel FunctionReference()
    {
        var model = NewModel("Category", "Function", "Usage", "What it does", "Example", "Result");
        model.BeginUpdate();
        foreach (var function in FunctionCatalog.All)
        {
            // An example that needs no columns is also run, as a formula, so the Result column is live.
            var parsed = FormulaParser.ParseCell(function.Example);
            bool standalone = parsed.Error == null && parsed.References.Count == 0
                && !parsed.Calls.Any(call => AnalyticFunctions.TryGet(call.Name, out _));

            // "=" + example starts with "==", so the example is shown as text instead of being calculated.
            model.AddRow(function.Category, function.Name, function.Signature, function.Summary,
                "=" + function.Example, standalone ? function.Example : string.Empty);
        }
        model.EndUpdate();
        return model;
    }

    // ── helpers ──

    /// <summary>A model whose column widths suit what they will hold.</summary>
    private static GridModel NewModel(params string[] columns)
    {
        var model = new GridModel();
        foreach (string header in columns)
        {
            int width = header switch
            {
                "Notes" => 560,
                "What it does" => 520,
                "Usage" => 300,
                "Example" => 280,
                _ => Math.Max(GridColumn.DefaultWidthFor(header), 90)
            };
            model.AddColumn(header, width);
        }
        return model;
    }
}
