namespace Columnwright;

/// <summary>
/// The example tables of the demo database. Each one shows a family of formulas at work on a small table, with notes
/// beside the cells that explain what to look at. They are ordinary tables: change anything, or delete them.
/// <para>
/// The program itself contains only the functions that cannot be written in terms of others. Everything that can is in the
/// <c>Library</c> table here, as plain definitions (see <see cref="FunctionLibrary"/>), so the library doubles as a set of
/// worked examples of building functions from the core ones.
/// </para>
/// </summary>
internal static class SampleTables
{
    public static List<TableEntry> Create()
    {
        var tables = new List<TableEntry>
        {
            new("Formulas", Formulas()),
            new("Analytics", Analytics()),
            new("Custom functions", CustomFunctions()),
            new(FunctionLibrary.TableName, Library()),
            new("Using the library", UsingTheLibrary()),
            new("Invoice", Invoice()),
            new("Rates", Rates()),
            new("Customers", Customers()),
            new("Orders", Orders()),
            new("Stock", Stock()),
            new("Sales", Sales()),
            new("Reorders", Reorders()),
            new("Queries", Queries()),
            new(global::Columnwright.Reports.TableName, SampleReports()),
            new("Function reference", FunctionReference()),
        };
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList()); // so that LookupByID reaches across them
        FunctionLibrary.Apply(tables); // the library's functions work in every table, this one included

        foreach (var (name, order) in RowOrders())
            tables.Single(t => t.Name == name).Model.DeclareRowOrder(order);
        return tables;
    }

    /// <summary>
    /// What each table goes by. Those whose rows tell a story in turn are numbered; the Library and Reports are looked up by
    /// name, so they need no order.
    /// </summary>
    private static IEnumerable<(string Table, TableOrder Order)> RowOrders() => new[]
    {
        ("Formulas", AsWritten()),
        ("Analytics", TableOrder.Of("Date")),
        ("Custom functions", AsWritten()),
        ("Using the library", TableOrder.Of("Date")),
        ("Invoice", AsWritten("Line")),
        ("Rates", AsWritten()),
        ("Customers", TableOrder.Of("Name")),
        ("Orders", TableOrder.Of("Order")),
        ("Stock", AsWritten()),
        ("Sales", TableOrder.Of("Order")),
        ("Reorders", TableOrder.Of("Sku")),
        ("Queries", AsWritten()),
        ("Function reference", AsWritten()),
    };

    private static TableOrder AsWritten(string column = TableOrder.RowColumn) => new() { By = new[] { column }, Numbered = true };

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
            "=UPPER(LEFT(Item, 3)) || \"-\" || Qty",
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
            "The previous row is the one before by Date: the bar above says that this table goes by it. LAG(Amount) is its Amount (blank on the first row).",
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
        model.SetChartDefinitions(new[]
        {
            KeyValuePair.Create("Amount by region", new ChartDefinition { X = "Region", Y = new[] { "Amount" } }),
            KeyValuePair.Create("Amount over time", new ChartDefinition { Type = "line", X = "Date", Y = new[] { "Amount" }, Split = "Region" }),
        });
        return model;
    }

    // ── Custom functions: defined once for the table, then used like any other function ──

    private static GridModel CustomFunctions()
    {
        var model = NewModel("Product", "Cost", "Price", "Margin %", "Tier", "Price with VAT", "Notes");

        (string Product, string Cost, string Price, string Note)[] products =
        {
            ("Widget", "4.20", "9.99", "Margin, Tier and WithVat are custom functions defined for this table."),
            ("Gadget", "15.00", "24.50", "Open the Text view to see them in the [functions] section, where you can edit them or add your own."),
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
            new KeyValuePair<string, string>("Tier", "margin => CASE WHEN margin >= 0.4 THEN \"high\" WHEN margin >= 0.25 THEN \"medium\" ELSE \"low\" END"),
            new KeyValuePair<string, string>("WithVat", "price => ROUND(price * 1.23, 2)"),
        });
        return model;
    }

    // ── Library: functions derived from the core ones, defined in plain sight ──

    /// <summary>One function of the sample library, with an example and (where it can be checked) the example's result.</summary>
    internal sealed record LibraryEntry(string Category, string Name, string Definition, string Summary, string Example, string? Expected);

    private static LibraryEntry L(string category, string name, string definition, string summary, string example, string? expected = null) =>
        new(category, name, definition, summary, example, expected);

    /// <summary>
    /// The sample library. Each function is built from core functions (or from earlier library functions); none needs code.
    /// <see cref="LibraryEntry.Expected"/> is what the example gives, checked by the tests; it is null where the example needs
    /// columns (it is shown on the "Using the library" sheet instead) or depends on today's date.
    /// </summary>
    internal static readonly IReadOnlyList<LibraryEntry> LibraryFunctions = new[]
    {
        // logic
        L("Logic", "TRUE", "() => 1", "The value true (1).", "=TRUE()", "1"),
        L("Logic", "FALSE", "() => 0", "The value false (0).", "=FALSE()", "0"),
        L("Logic", "XOR", "a, b => AND(OR(a, b), NOT(AND(a, b)))", "1 when exactly one of the two is true.", "=XOR(1, 0)", "1"),
        L("Logic", "Between", "x, low, high => AND(x >= low, x <= high)", "1 when x lies from low to high, ends included.", "=Between(5, 1, 10)", "1"),
        L("Logic", "IfBlank", "value, fallback => IF(ISBLANK(value), fallback, value)", "The value, or the fallback when it is blank.", "=IfBlank(Notes, \"none\")"),
        L("Logic", "SafeDiv", "a, b, fallback => IFERROR(a / b, fallback)", "a divided by b, or the fallback when that fails.", "=SafeDiv(1, 0, \"n/a\")", "n/a"),

        // maths
        L("Math", "Sign", "x => IF(x > 0, 1, IF(x < 0, -1, 0))", "1, 0 or -1 according to the sign of x.", "=Sign(-7)", "-1"),
        L("Math", "Int", "x => FLOOR(x)", "x rounded down to a whole number.", "=Int(-3.5)", "-4"),
        L("Math", "Trunc", "x, digits => ROUNDDOWN(x, digits)", "x with the digits after the given decimals cut off.", "=Trunc(-3.789, 1)", "-3.7"),
        L("Math", "IsEven", "n => MOD(n, 2) = 0", "1 when n is even.", "=IsEven(4)", "1"),
        L("Math", "IsOdd", "n => MOD(n, 2) = 1", "1 when n is odd.", "=IsOdd(4)", "0"),
        L("Math", "Clamp", "x, low, high => MIN(MAX(x, low), high)", "x, held between low and high.", "=Clamp(15, 0, 10)", "10"),
        L("Math", "MRound", "x, multiple => ROUND(x / multiple, 0) * multiple", "x rounded to the nearest multiple.", "=MRound(17, 5)", "15"),
        L("Math", "Log", "x, base => LN(x) / LN(base)", "The logarithm of x in the given base.", "=ROUND(Log(8, 2), 6)", "3"),
        L("Math", "Log10", "x => LN(x) / LN(10)", "The base-10 logarithm of x.", "=ROUND(Log10(1000), 6)", "3"),
        L("Math", "Pi", "() => 3.141592653589793", "The number pi.", "=Pi()", "3.14159265358979"),
        L("Math", "Radians", "degrees => degrees * Pi() / 180", "Degrees converted to radians.", "=ROUND(Radians(180), 6)", "3.141593"),
        L("Math", "Degrees", "radians => radians * 180 / Pi()", "Radians converted to degrees.", "=Degrees(Pi())", "180"),
        L("Math", "Tan", "angle => SIN(angle) / COS(angle)", "The tangent of an angle in radians.", "=ROUND(Tan(Radians(45)), 6)", "1"),
        L("Math", "Atan", "x => ATAN2(1, x)", "The angle (radians) whose tangent is x.", "=ROUND(Degrees(Atan(1)), 6)", "45"),
        L("Math", "Asin", "x => ATAN2(SQRT(1 - x * x), x)", "The angle (radians) whose sine is x.", "=ROUND(Degrees(Asin(0.5)), 6)", "30"),
        L("Math", "Acos", "x => ATAN2(x, SQRT(1 - x * x))", "The angle (radians) whose cosine is x.", "=ROUND(Degrees(Acos(0.5)), 6)", "60"),
        L("Math", "Distance", "x1, y1, x2, y2 => SQRT(POWER(x2 - x1, 2) + POWER(y2 - y1, 2))", "The straight-line distance between two points.", "=Distance(0, 0, 3, 4)", "5"),
        L("Math", "PctChange", "now, before => (now - before) / before", "The change from before to now, as a fraction.", "=PctChange(120, 100)", "0.2"),

        // finance
        L("Finance", "Pmt", "rate, periods, present => IF(rate = 0, -present / periods, -present * rate / (1 - POWER(1 + rate, -periods)))",
            "The payment per period that pays off a loan.", "=ROUND(Pmt(0.05 / 12, 360, 200000), 2)", "-1073.64"),
        L("Finance", "Fv", "rate, periods, payment, present => IF(rate = 0, -(present + payment * periods), -(present * POWER(1 + rate, periods) + payment * (POWER(1 + rate, periods) - 1) / rate))",
            "The future value of regular payments.", "=ROUND(Fv(0.06 / 12, 120, -100, 0), 2)", "16387.93"),
        L("Finance", "Pv", "rate, periods, payment => IF(rate = 0, -payment * periods, -payment * (1 - POWER(1 + rate, -periods)) / rate)",
            "The present value of regular payments.", "=ROUND(Pv(0.05 / 12, 360, Pmt(0.05 / 12, 360, 200000)), 2)", "200000"),
        L("Finance", "Compound", "principal, rate, years => principal * POWER(1 + rate, years)", "A sum grown with compound interest.", "=ROUND(Compound(1000, 0.05, 10), 2)", "1628.89"),

        // text
        L("Text", "Contains", "text, part => ISNUMBER(FIND(part, text))", "1 when the text contains the part (matching capitals).", "=Contains(\"hello world\", \"o w\")", "1"),
        L("Text", "StartsWith", "text, prefix => LEFT(text, LEN(prefix)) = prefix", "1 when the text begins with the prefix.", "=StartsWith(\"hello\", \"he\")", "1"),
        L("Text", "EndsWith", "text, suffix => RIGHT(text, LEN(suffix)) = suffix", "1 when the text ends with the suffix.", "=EndsWith(\"hello\", \"lo\")", "1"),
        L("Text", "Search", "find, within => FIND(UPPER(find), UPPER(within))", "Like FIND, but ignoring capitals.", "=Search(\"WORLD\", \"hello world\")", "7"),
        L("Text", "Replace", "text, start, count, replacement => LEFT(text, start - 1) || replacement || MID(text, start + count, LEN(text))",
            "Replaces count characters from position start.", "=Replace(\"abcdef\", 3, 2, \"XY\")", "abXYef"),
        L("Text", "TextBefore", "text, delimiter => LEFT(text, FIND(delimiter, text) - 1)", "The text before the first delimiter.", "=TextBefore(\"john@example.com\", \"@\")", "john"),
        L("Text", "TextAfter", "text, delimiter => MID(text, FIND(delimiter, text) + LEN(delimiter), LEN(text))", "The text after the first delimiter.", "=TextAfter(\"john@example.com\", \"@\")", "example.com"),
        L("Text", "FirstWord", "text => IFERROR(TextBefore(text, \" \"), text)", "The first word of the text.", "=FirstWord(\"hello big world\")", "hello"),
        L("Text", "PadLeft", "text, width, fill => RIGHT(REPT(fill, width) || text, width)", "The text padded on the left to a width.", "=PadLeft(42, 5, \"0\")", "00042"),
        L("Text", "PadRight", "text, width, fill => LEFT(text || REPT(fill, width), width)", "The text padded on the right to a width.", "=PadRight(\"ab\", 5, \".\")", "ab..."),
        L("Text", "CountChar", "text, character => LEN(text) - LEN(SUBSTITUTE(text, character, \"\"))", "How many times a character occurs in the text.", "=CountChar(\"banana\", \"a\")", "3"),
        L("Text", "Initials", "first, last => UPPER(LEFT(first, 1) || LEFT(last, 1))", "The initials of a first and last name.", "=Initials(\"ada\", \"lovelace\")", "AL"),
        L("Text", "Money", "x => TEXT(x, \"#,##0.00\")", "A number with thousands separators and two decimals.", "=Money(1234.5)", "1,234.50"),
        L("Text", "PercentText", "x => TEXT(x, \"0.0%\")", "A fraction shown as a percentage.", "=PercentText(0.256)", "25.6%"),

        // dates
        L("Date", "EoMonth", "date, months => DATE(YEAR(date), MONTH(date) + months + 1, 0)", "The last day of the month, some months away.", "=TEXT(EoMonth(\"2025-01-15\", 1), \"yyyy-mm-dd\")", "2025-02-28"),
        L("Date", "EDate", "date, months => MIN(DATE(YEAR(date), MONTH(date) + months, DAY(date)), EoMonth(date, months))", "The same day some months away (the month's last day if it has no such day).", "=TEXT(EDate(\"2025-01-31\", 1), \"yyyy-mm-dd\")", "2025-02-28"),
        L("Date", "Days", "end, start => DATEVALUE(end) - DATEVALUE(start)", "The number of days from start to end.", "=Days(\"2025-03-01\", \"2025-01-01\")", "59"),
        L("Date", "AddDays", "date, days => DATEVALUE(date) + days", "A date some days later (as a serial number).", "=TEXT(AddDays(\"2025-01-31\", 1), \"yyyy-mm-dd\")", "2025-02-01"),
        L("Date", "IsoDate", "date => TEXT(date, \"yyyy-mm-dd\")", "A date shown as yyyy-mm-dd.", "=IsoDate(DATE(2025, 1, 3))", "2025-01-03"),
        L("Date", "Quarter", "date => ROUNDUP(MONTH(date) / 3, 0)", "The quarter of the year, 1 to 4.", "=Quarter(\"2025-05-17\")", "2"),
        L("Date", "IsWeekend", "date => WEEKDAY(date, 2) > 5", "1 when the date is a Saturday or Sunday.", "=IsWeekend(\"2025-01-04\")", "1"),
        L("Date", "DayName", "date => TEXT(date, \"dddd\")", "The name of the weekday.", "=DayName(\"2025-01-03\")", "Friday"),
        L("Date", "MonthName", "date => TEXT(date, \"mmmm\")", "The name of the month.", "=MonthName(\"2025-01-03\")", "January"),
        L("Date", "StartOfMonth", "date => DATE(YEAR(date), MONTH(date), 1)", "The first day of the month.", "=IsoDate(StartOfMonth(\"2025-01-17\"))", "2025-01-01"),
        L("Date", "Age", "birth => YEAR(TODAY()) - YEAR(birth) - IF(OR(MONTH(TODAY()) < MONTH(birth), AND(MONTH(TODAY()) = MONTH(birth), DAY(TODAY()) < DAY(birth))), 1, 0)",
            "Whole years from a birth date to today.", "=Age(\"1990-06-15\")"),

        // analytic: these take a column (an expression evaluated on every row), see "Using the library"
        L("Analytic", "PctOfTotal", "x => x / COLUMN_SUM(x)", "Each value as a fraction of the column's total.", "=PctOfTotal(Amount)"),
        L("Analytic", "PctOfGroup", "x, key => x / COLUMN_SUM(x BY key)", "Each value as a fraction of its group's total.", "=PctOfGroup(Amount, Region)"),
        L("Analytic", "Change", "x => x - LAG(x, 1, x)", "The change from the previous row (0 on the first row).", "=Change(Amount)"),
        L("Analytic", "ChangePct", "x => IFERROR((x - LAG(x)) / LAG(x), \"\")", "The change from the previous row, as a fraction.", "=ChangePct(Amount)"),
        L("Analytic", "CumPct", "x => RUNNING_SUM(x) / COLUMN_SUM(x)", "The running total as a fraction of the total.", "=CumPct(Amount)"),
        L("Analytic", "VsAverage", "x => x - COLUMN_AVG(x)", "How far each value is from the column's average.", "=VsAverage(Amount)"),
        L("Analytic", "Normalize", "x => (x - COLUMN_MIN(x)) / (COLUMN_MAX(x) - COLUMN_MIN(x))", "Each value scaled to run from 0 (smallest) to 1 (largest).", "=Normalize(Amount)"),
        L("Analytic", "StdevAll", "x => SQRT((COLUMN_SUM(x * x) - COLUMN_SUM(x) * COLUMN_SUM(x) / COLUMN_COUNT(x)) / (COLUMN_COUNT(x) - 1))", "The sample standard deviation of the whole column.", "=StdevAll(Amount)"),
        L("Analytic", "ZScore", "x => (x - COLUMN_AVG(x)) / StdevAll(x)", "How many standard deviations each value is from the average.", "=ZScore(Amount)"),
        L("Analytic", "CountIf", "test => COLUMN_SUM(IF(test, 1, 0))", "How many rows satisfy a test.", "=CountIf(Amount > 100)"),
        L("Analytic", "SumIf", "test, x => COLUMN_SUM(IF(test, x, 0))", "The total of x over the rows that satisfy a test.", "=SumIf(Region = \"East\", Amount)"),
        L("Analytic", "AvgIf", "test, x => SumIf(test, x) / CountIf(test)", "The average of x over the rows that satisfy a test.", "=AvgIf(Region = \"West\", Amount)"),
        L("Analytic", "CountIfBy", "test, key => COLUMN_SUM(IF(test, 1, 0) BY key)", "Like CountIf, within each group.", "=CountIfBy(Amount > 80, Region)"),
        L("Analytic", "SumIfBy", "test, x, key => COLUMN_SUM(IF(test, x, 0) BY key)", "Like SumIf, within each group.", "=SumIfBy(Amount > 80, Amount, Region)"),
        L("Analytic", "IsTop", "x, n => RANK(x) <= n", "1 when x is among the n largest.", "=IsTop(Amount, 3)"),
        L("Analytic", "IsFirst", "key => ROW_NUMBER(BY key) = 1", "1 on the first row of each group.", "=IsFirst(Region)"),
        L("Analytic", "IsLast", "key => ROW_NUMBER(BY key) = ROW_COUNT(BY key)", "1 on the last row of each group.", "=IsLast(Region)"),
        L("Analytic", "DaysSincePrevious", "date => Days(date, LAG(date, 1, date))", "Days since the previous row's date (0 on the first row).", "=DaysSincePrevious(Date)"),
    };

    private static GridModel Library()
    {
        var model = NewModel("Function", "Category", "Definition", "What it does", "Example", "Result");
        model.BeginUpdate();
        foreach (var f in LibraryFunctions)
        {
            // An example that needs no columns is also run, so the Result column is live (Example starts "==", so it is shown as text).
            var parsed = FormulaParser.ParseCell(f.Example);
            bool standalone = parsed.Error == null && parsed.References.Count == 0
                && !parsed.Calls.Any(call => AnalyticFunctions.TryGet(call.Name, out _));
            model.AddRow(f.Name, f.Category, f.Definition, f.Summary, "=" + f.Example, standalone ? f.Example : string.Empty);
        }

        // room to add your own: a name and a definition in a blank row, and it works in every table
        model.AddRow("", "", "", "Add your own functions in the blank rows below: a name, and a definition such as  x => x * 2.  They work in every table.", "", "");
        for (int i = 0; i < 14; i++) model.AddRow("", "", "", "", "", "");
        model.EndUpdate();
        return model;
    }

    // ── Using the library: the derived functions at work ──

    private static GridModel UsingTheLibrary()
    {
        var model = NewModel("Date", "Region", "Amount", "Day", "Quarter", "Month end", "% of total", "% of region", "Change",
            "Change %", "Cumulative %", "Vs average", "Z-score", "Top 3", "First in region", "Days since previous",
            "East total", "Over 80, in region", "Notes");

        string[] notes =
        {
            "Every blue column uses a function from the Library table; none is built into the program.",
            "PctOfTotal(Amount) is just Amount / COLUMN_SUM(Amount): open the Library table to read it.",
            "SumIf(Region = \"East\", Amount) takes a whole test as its first argument, so it can say anything.",
            "Edit a definition in the Library table and every table that uses it updates.",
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
            model.AddRow(date, region, amount,
                "=DayName(Date)",
                "=Quarter(Date)",
                "=IsoDate(EoMonth(Date, 0))",
                "=ROUND(PctOfTotal(Amount) * 100, 1)",
                "=ROUND(PctOfGroup(Amount, Region) * 100, 1)",
                "=Change(Amount)",
                "=TEXT(ChangePct(Amount), \"0.0%\")",
                "=TEXT(CumPct(Amount), \"0.0%\")",
                "=ROUND(VsAverage(Amount), 1)",
                "=ROUND(ZScore(Amount), 2)",
                "=IsTop(Amount, 3)",
                "=IsFirst(Region)",
                "=DaysSincePrevious(Date)",
                "=SumIf(Region = \"East\", Amount)",
                "=SumIfBy(Amount > 80, Amount, Region)",
                i < notes.Length ? notes[i] : "");
        }
        model.EndUpdate();
        return model;
    }

    // ── Invoice and Rates: values are the totals and constants that belong to a whole table ──

    private static GridModel Invoice()
    {
        var model = NewModel("Item", "Qty", "Price", "Line total", "Share %", "Notes");

        string[] notes =
        {
            "Press F4 (or click Values on the right) to see the totals. They are named formulas that belong to the whole table.",
            "Line total is an ordinary formula. Subtotal adds it up: COLUMN_SUM([Line total]).",
            "Share % uses a value by name: =ROUND([Line total] / Subtotal * 100, 1).",
            "VAT rate comes from the Rates table: LookupByID(\"rate-vat\").Rate. Change it there.",
            "Units sold asks the Sales table with SQL(). It shows #SQL? until you press F9.",
            "Raise a Qty until Amount due passes Credit limit: a validation watches the two values.",
        };

        (string Item, string Qty, string Price)[] lines =
        {
            ("Widget", "10", "9.99"), ("Gadget", "4", "24.50"), ("Sprocket", "12", "7.25"),
            ("Flange", "25", "1.80"), ("Bracket", "2", "15.00"), ("Valve", "1", "89.90"),
        };

        model.BeginUpdate();
        for (int i = 0; i < lines.Length; i++)
            model.AddRow(lines[i].Item, lines[i].Qty, lines[i].Price,
                "=Qty * Price",
                "=ROUND([Line total] / Subtotal * 100, 1)",
                notes[i]);
        model.EndUpdate();

        model.SetValueDefinitions(new[]
        {
            Value("Subtotal", "COLUMN_SUM([Line total])"),
            Value("VAT rate", "LookupByID(\"rate-vat\").Rate"),
            Value("VAT", "ROUND(Subtotal * [VAT rate], 2)"),
            Value("Free shipping from", "500"),
            Value("Shipping", "IF(Subtotal >= [Free shipping from], 0, 15)"),
            Value("Amount due", "Subtotal + VAT + Shipping"),
            Value("Credit limit", "1000"),
            Value("Lines over 50", "CountIf([Line total] > 50)"),
            Value("Units sold", "SQL(\"SELECT TOTAL(Qty) FROM Sales\")"),
        });
        model.SetValidationDefinitions(new[] { Validation("Amount due is within the credit limit", "[Amount due] <= [Credit limit]") });
        return model;
    }

    private static GridModel Rates()
    {
        var model = NewModel("Rate name", "Rate", "As percent", "ID", "Notes");
        model.BeginUpdate();
        model.AddRow("VAT", "0.23", "=TEXT(Rate, \"0%\")", "rate-vat", "The Invoice table reads this rate by its ID. IDs are normally generated; this one is typed so it can be read.");
        model.AddRow("Reduced VAT", "0.09", "=TEXT(Rate, \"0%\")", "rate-reduced", "To use this one instead, edit the VAT rate value on Invoice.");
        model.EndUpdate();
        return model;
    }

    // ── Customers and Orders: each customer is stored once, and orders link to them ──

    private static GridModel Customers()
    {
        var model = NewModel("Name", "City", "Orders", "Orders count", "Total Amount", "ID", "Notes");
        model.BeginUpdate();
        model.AddRow("Acme", "Leeds", "", "", "", "cust-acme",
            "Each customer is stored once. Change this name and every order shows the new one.");
        model.AddRow("Birch & Co", "York", "", "", "", "cust-birch",
            "Orders lists the rows that link here. Double-click a name to go to it.");
        model.AddRow("Cobalt", "Hull", "", "", "", "cust-cobalt",
            "The count and total are column formulas: =CountByID(Orders) and =SumByID(Orders).Amount.");
        model.EndUpdate();
        model.SetColumnFormat(2, ColumnFormat.Backlinks("Orders", "Customer"));
        model.SetColumnRules(3, "=CountByID(Orders)", null);
        model.SetColumnRules(4, "=SumByID(Orders).Amount", null);
        return model;
    }

    private static GridModel Orders()
    {
        var model = NewModel("Order", "Customer", "Amount", "City", "ID", "Notes");
        (string Order, string Customer, string Amount, string Note)[] orders =
        {
            ("2001", "cust-acme", "120", "Customer is a link: type to choose one, or add a new one from the list."),
            ("2002", "cust-birch", "75", "City is read through the link: =LookupByID(Customer).City."),
            ("2003", "cust-acme", "310", "To do this to your own data, right-click a column of names and choose Make a Table from This Column."),
            ("2004", "cust-cobalt", "48", ""),
            ("2005", "cust-acme", "99.50", ""),
        };

        model.BeginUpdate();
        foreach (var (order, customer, amount, note) in orders)
            model.AddRow(order, customer, amount, "", "order-" + order, note);
        model.EndUpdate();
        model.SetColumnFormat(1, ColumnFormat.Link("Customers"));
        model.SetColumnRules(3, "=LookupByID(Customer).City", null);
        return model;
    }

    // ── Stock, Sales, Reorders, Queries: SQL() asks questions of the tables when you choose Run SQL ──

    private static GridModel Stock()
    {
        var model = NewModel("Sku", "Item", "OnHand", "Minimum", "Sold", "Available", "OnOrder", "Reorder", "Notes");

        string[] notes =
        {
            "Data > Run SQL (F9) runs the SQL() formulas. Until then they show #SQL?.",
            "Sold asks the Sales table: =SQL(\"SELECT TOTAL(Qty) FROM Sales WHERE Sku = ?\", Sku). The ? takes this row's Sku.",
            "Available and Reorder are ordinary formulas that use the answers.",
            "A query only shows its answer; it never changes a table. Run it again after editing.",
        };

        (string Sku, string Item, string OnHand, string Minimum)[] items =
        {
            ("W-1", "Widget", "12", "10"), ("G-1", "Gadget", "40", "15"),
            ("S-1", "Sprocket", "22", "20"), ("F-1", "Flange", "90", "25"),
        };

        model.BeginUpdate();
        for (int i = 0; i < items.Length; i++)
            model.AddRow(items[i].Sku, items[i].Item, items[i].OnHand, items[i].Minimum,
                "=SQL(\"SELECT TOTAL(Qty) FROM Sales WHERE Sku = ?\", Sku)",
                "=OnHand - Sold",
                "=SQL(\"SELECT TOTAL(Qty) FROM Reorders WHERE Sku = ? AND Status = 'open'\", Sku)",
                "=IF(Available + OnOrder < Minimum, Minimum * 2 - Available - OnOrder, 0)",
                notes[i]);
        model.EndUpdate();
        model.SetValidationDefinitions(new[]
        {
            Validation("Stock cannot be negative", "OnHand >= 0"),
            Validation("Each SKU appears once", "COLUMN_COUNT(Sku BY Sku) = 1"),
        });
        return model;
    }

    private static GridModel Sales()
    {
        var model = NewModel("Order", "Sku", "Qty", "Status", "Item", "Notes");

        (string Order, string Sku, string Qty, string Status)[] sales =
        {
            ("1001", "G-1", "5", "shipped"), ("1002", "W-1", "4", "new"),
            ("1003", "S-1", "6", "new"), ("1004", "F-1", "10", "new"),
        };

        model.BeginUpdate();
        for (int i = 0; i < sales.Length; i++)
            model.AddRow(sales[i].Order, sales[i].Sku, sales[i].Qty, sales[i].Status,
                "=SQL(\"SELECT Item FROM Stock WHERE Sku = ?\", Sku)",
                i == 0 ? "Item looks up the name in the Stock table." : "");
        model.EndUpdate();
        model.SetValidationDefinitions(new[]
        {
            Validation("Quantity must be above zero", "Qty > 0"),
            Validation("Status is new or shipped", "Status = \"new\" OR Status = \"shipped\""),
        });
        return model;
    }

    private static GridModel Reorders()
    {
        var model = NewModel("Sku", "Qty", "Status", "Size", "Notes");
        model.BeginUpdate();
        model.AddRow("F-1", "30", "received", "=IF(Qty >= 20, \"large\", \"small\")", "Stock counts the open ones as OnOrder.");
        model.AddRow("W-1", "10", "open", "=IF(Qty >= 20, \"large\", \"small\")", "");
        model.EndUpdate();
        model.SetValidationDefinitions(new[]
        {
            Validation("Status is open or received", "Status = \"open\" OR Status = \"received\""),
        });
        return model;
    }

    private static GridModel Queries()
    {
        var model = NewModel("Question", "Answer", "Detail", "Notes");
        model.BeginUpdate();
        model.AddRow("Units sold", "=SQL(\"SELECT TOTAL(Qty) FROM Sales\")", "",
            "A query gives one value: total the rows, or end with LIMIT 1.");
        model.AddRow("Best seller, and its units",
            "=SQL(\"SELECT Sku FROM Sales GROUP BY Sku ORDER BY SUM(Qty) DESC LIMIT 1\")",
            "=SQL(\"SELECT TOTAL(Qty) FROM Sales WHERE Sku = ?\", Answer)",
            "Detail uses Answer, so it waits for that query first, without being told to.");
        model.AddRow("Items below minimum",
            "=SQL(\"SELECT COUNT(*) FROM Stock WHERE Available < Minimum\" STEP 2)",
            "=SQL(\"SELECT group_concat(Item, ', ') FROM Stock WHERE Available < Minimum\" STEP 2)",
            "STEP 2 runs after step 1, so the Available column it reads has been worked out.");
        model.EndUpdate();
        return model;
    }

    private static KeyValuePair<string, string> Validation(string name, string validation) => new(name, validation);

    private static KeyValuePair<string, string> Value(string name, string formula) => new(name, formula);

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
                && function.Name != SqlStatement.FunctionName // running it would leave a real statement waiting
                && !parsed.Calls.Any(call => AnalyticFunctions.TryGet(call.Name, out _));

            // "=" + example starts with "==", so the example is shown as text instead of being calculated.
            model.AddRow(function.Category, function.Name, function.Signature, function.Summary,
                "=" + function.Example, standalone ? function.Example : string.Empty);
            if (function.Name == "IF") // not a function, but it is here that it will be looked for
                model.AddRow("Logic", CaseWords.Start, CaseWords.Usage, CaseWords.Summary, "=" + CaseWords.Example, CaseWords.Example);
        }
        model.EndUpdate();
        return model;
    }

    // ── Reports: saved queries, run from Data > Reports ──

    private static GridModel SampleReports()
    {
        var model = global::Columnwright.Reports.CreateTable();
        model.AddRow("Amounts by region", "The ledger on Analytics, then its totals.", """
            -- Detail
            SELECT Region, Date, Amount FROM Analytics WHERE Region <> '' ORDER BY Region, Date;
            -- Totals by region
            -- chart: column y=Total
            SELECT Region, COUNT(*) AS Entries, SUM(Amount) AS Total FROM Analytics WHERE Region <> '' GROUP BY Region ORDER BY Total DESC;
            """);
        model.AddRow("Large orders", "A temporary table made by one statement and read by the next two.", """
            CREATE TEMP TABLE large AS SELECT Item, Qty, Gross FROM Formulas WHERE CAST(Gross AS REAL) >= 100;
            -- Orders of 100 or more
            SELECT * FROM large ORDER BY CAST(Gross AS REAL) DESC;
            -- Their total
            SELECT COUNT(*) AS Orders, ROUND(SUM(Gross), 2) AS Gross FROM large;
            """);
        return model;
    }

    // ── helpers ──

    /// <summary>A model with room for the long texts of some columns; the others are fitted to what they hold.</summary>
    private static GridModel NewModel(params string[] columns)
    {
        var model = new GridModel();
        foreach (string header in columns)
        {
            model.SetColumnWidth(model.AddColumn(header), header switch
            {
                "Notes" => 68,
                "What it does" => 64,
                _ => null
            });
        }
        return model;
    }
}
