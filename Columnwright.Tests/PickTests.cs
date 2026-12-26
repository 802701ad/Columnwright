namespace Columnwright;

/// <summary>Picking cells while a formula is typed: where that can be done, and what it writes.</summary>
internal static class PickTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Places();
        Words();
        Unfinished();
        Sources();
        RandomTables();
    }

    private static GridModel Sheet(string columns, params string[] rows)
    {
        var model = new GridModel();
        foreach (string column in columns.Split(',')) model.AddColumn(column);
        foreach (string row in rows) model.AddRow(row.Split(','));
        return model;
    }

    /// <summary>The caret is at the |: "name" where only a column's name can go, "cell" where any cell can, "-" where none can.</summary>
    private static void Places()
    {
        foreach (var (text, expected) in new[]
        {
            ("=|", "cell"), ("= |", "cell"), ("=A + |", "cell"), ("=A+| B", "-"), ("=A+|)", "cell"), ("=(|", "cell"), ("=(|) * 2", "cell"),
            ("=IF(A > |", "cell"), ("=IF(A, |, 2)", "cell"), ("=A || |", "cell"), ("=A ? | : 2", "cell"), ("=A = |", "cell"), ("=-|", "cell"),
            ("=A|", "-"), ("=A |", "-"), ("=1|", "-"), ("=(A)|", "-"), ("=|A", "-"), ("=\"x|", "-"), ("=\"x\"|", "-"), ("=[Unit |", "-"), ("=\"a\" || \"(|", "-"),
            ("=A > 1 AND |", "cell"), ("=A OR|", "cell"), ("=AND|", "-"), ("=AND(|", "cell"),
            ("=LAG(|", "name"), ("=LAG(A - |", "name"), ("=LAG(A, 1, |", "cell"), ("=LAG(A, 1, 0 BY |", "name"), ("=LAG(A ORDER BY |", "name"),
            ("=RUNNING_SUM(IF(|", "name"), ("=LAG(A) - |", "cell"), ("=SUM(|", "cell"), ("=SUM(LAG(A), |", "cell"), ("=ROW_NUMBER(BY |", "name"),
            ("=LookupByID(A).|", "-"), ("|", "-"), ("text|", "-"), ("==|", "-"), ("|=", "-"),
        })
        {
            int caret = text.StartsWith("=A || ") || text.StartsWith("=\"a\" ||") ? text.LastIndexOf('|') : text.IndexOf('|');
            string typed = text.Remove(caret, 1);
            Check($"pick: place {text}", FormulaHelp.FindPick(typed, caret, caret) switch { null => "-", true => "name", false => "cell" }, expected);
        }
        Check("pick: in place of a selection", FormulaHelp.FindPick("=A + LAG(B) * 2", 5, 11), false);
        Check("pick: not of half a name", FormulaHelp.FindPick("=Amount", 3, 5), null);
    }

    private static void Words()
    {
        var m = Sheet("Period,Value,Unit price", "Year 1,1000,1", "Year 2,,2", "Year 3,,3", "Year 5,,5", "Year 4,,4");
        string? Text(int from, int row, int column, bool columnOnly = false) => m.PickFor(from, row, column, columnOnly).Text;
        m.DeclareRowOrder(TableOrder.Of("Period")); // puts Year 4 before Year 5
        Check("pick: the same row", Text(1, 1, 2), "[Unit price]");
        Check("pick: the row above", Text(1, 0, 1), "LAG(Value)");
        Check("pick: three rows above", Text(3, 0, 2), "LAG([Unit price], 3)");
        Check("pick: the row below", Text(1, 2, 1), "LEAD(Value)");
        Check("pick: two rows below", Text(1, 3, 1), "LEAD(Value, 2)");
        Check("pick: a column", Text(1, -1, 1), "Value");
        Check("pick: where a function goes through the rows", Text(1, 0, 1, columnOnly: true), "Value");
        Check("pick: says by what", m.PickFor(1, 0, 1, false).Note, "Value of Year 1, the row before this one by Period. Every other row reads its own row before.");
        Check("pick: says how to refer to one cell", m.PickFor(3, 0, 1, false).Note.Contains("named value"), true);

        // Typed at the bottom, but not yet in its place: "before" is by Period all the same.
        m.AddRow("Year 2.5", "", "");
        Check("pick: from a row still out of place", $"{Text(5, 4, 1)} {Text(5, 1, 1)}", "LEAD(Value, 3) LAG(Value)");

        m.DeclareRowOrder(TableOrder.Of("Period") with { LastFirst = true });
        Check("pick: newest on top", $"{m.GetCell(0, 0)} {Text(0, 1, 1)} {Text(1, 0, 1)}", "Year 5 LAG(Value) LEAD(Value)");

        m = Sheet("Account,Date,Amount", "A,1,1", "A,2,2", "B,1,3", "B,3,4");
        m.DeclareRowOrder(TableOrder.Of("Account", "Date") with { Separate = new[] { "Account" } });
        Check("pick: within a group", Text(3, 2, 2), "LAG(Amount)");
        Check("pick: not from another group", (Text(2, 1, 2), m.PickFor(2, 1, 2, false).Note.Contains("another Account")), ((string?)null, true));

        m = Sheet("A,V", "pen,1", "axe,2", "pen,3");
        Check("pick: no order chosen", $"{Text(2, 0, 1)} {Text(0, 1, 1)}", "LAG(V, 2) LEAD(V)");
        m = Sheet("Date,V", "2025-03-01,1", "2025-02-01,2", "2025-01-01,3", "2024-12-01,3");
        Check("pick: none chosen, but plainly newest first", Text(0, 1, 1), "LAG(V)");
    }

    /// <summary>Rows whose place isn't known yet, because the formula is typed first.</summary>
    private static void Unfinished()
    {
        var m = Sheet("Period,V", "Year 1,1", "Year 2,2", "Year 3,3", ",", ",");
        m.DeclareRowOrder(TableOrder.Of("Period"));
        Check("pick: a new row comes after the others", $"{m.PickFor(3, 2, 1, false).Text} {m.PickFor(3, 0, 1, false).Text}", "LAG(V) LAG(V, 3)");
        m.InsertRow(1);
        Check("pick: one put between two rows belongs there", $"{m.PickFor(1, 0, 1, false).Text} {m.PickFor(1, 2, 1, false).Text}", "LAG(V) LEAD(V)");
        Check("pick: an unused row", m.PickFor(3, 4, 1, false).Text, "LEAD(V)");

        m = Sheet("Period,V", "Year 3,3", "Year 2,2", "Year 1,1", ",");
        m.DeclareRowOrder(TableOrder.Of("Period") with { LastFirst = true });
        Check("pick: a new row where the newest is on top", m.PickFor(3, 0, 1, false).Text, "LAG(V)");
    }

    /// <summary>The cells of other rows that a formula reads, which the grid outlines.</summary>
    private static void Sources()
    {
        var m = Sheet("Period,Value,Loss,Gift,out", "Year 1,1000,=Value * 0.2,Bob,", "Year 2,=LAG(Value) - LAG(Loss),=Value * 0.2,Ann,", "Year 3,=LAG(Value) - LAG(Loss),=Value * 0.2,Cid,", "Year 4,=LAG(Value) - LAG(Loss),=Value * 0.2,Ann,");
        m.DeclareRowOrder(TableOrder.Of("Period"));
        string Reads(int row, int column) => string.Join(" ", m.SourcesOf(row, column).Select(s => $"{m.GetCell(s.Row, 0)[5..]}.{m.Columns[s.Column].Header}"));
        string Of(string formula, int row = 2)
        {
            m.SetCell(row, 4, formula);
            return Reads(row, 4);
        }

        Check("source: the row before", Reads(3, 1), "3.Value 3.Loss");
        Check("source: said in words", m.DescribeSources(3, 1), "Reads Value and Loss of Year 3.");
        Check("source: only this row", (Reads(3, 2), m.DescribeSources(3, 2)), ("", (string?)null));
        Check("source: not a formula", Reads(0, 1), "");
        Check("source: nothing before the first", Of("=LAG(Value, 1, LEAD(Loss))", 0), "2.Loss");
        Check("source: an expression", Of("=LEAD(Value * Loss)"), "4.Value 4.Loss");
        Check("source: one inside the other", Of("=LAG(LAG(Value))"), "1.Value");
        Check("source: two different rows", Of("=LAG(Value) + IF(Value > 1, LEAD(Loss), 0)"), "2.Value 4.Loss");
        Check("source: in words", m.DescribeSources(2, 4), "Reads Value of Year 2, Loss of Year 4.");
        Check("source: the first and the last", Of("=FIRST(Value) + LAST(Value)"), "1.Value 4.Value");
        Check("source: an order of its own", Of("=LAG(Value ORDER BY Value)"), "4.Value");
        Check("source: within a group", Of("=LAG(Value BY Gift)", 3), "2.Value");
        m.SetFunctionDefinitions(new[] { KeyValuePair.Create("Before", "x => LAG(x)") });
        Check("source: through a custom function", Of("=Before(Value)"), "2.Value");
        Check("source: a running total has none", (Of("=RUNNING_SUM(Value)"), m.DescribeSources(2, 4)), ("", (string?)null));

        m.View.Sort(3, false);
        Check("source: a sort makes no difference", Reads(3, 1), "3.Value 3.Loss");
        Check("source: a running total in a sorted grid", m.DescribeSources(2, 4), "RUNNING_SUM goes through the rows by Period, not as sorted here.");
        m.View.Clear();
        m.View.Filter(3, new[] { "Ann" });
        Check("source: hidden", m.DescribeSources(3, 1), "Reads Value and Loss of Year 3 (hidden by the filter).");
        m.View.Clear();

        m.SetCell(1, 0, "Year 3");
        Check("source: rows of the same name are told apart", m.DescribeRow(2), "Year 3 (row 3)");
        m.SetRowOrder(null);
        Check("source: without an order there is a circle", (m.GetCell(3, 1), Reads(3, 1)), ("#CYCLE!", ""));
        Check("source: but others go by the rows as they are", (Of("=LAG(Gift)", 3), m.DescribeSources(3, 4)), ("3.Gift", "Reads Gift of row 3."));
    }

    /// <summary>What a pick writes must calculate to the cell that was picked, however the rows are ordered and stored.</summary>
    private static void RandomTables()
    {
        var random = new Random(7);
        int wrong = 0, picked = 0, refused = 0;
        string first = string.Empty;
        for (int t = 0; t < 300; t++)
        {
            var m = new GridModel();
            foreach (string column in new[] { "G", "K", "V", "out" }) m.AddColumn(column);
            int rows = random.Next(2, 12);
            for (int r = 0; r < rows; r++)
                if (random.Next(6) == 0) m.AddRow("", "", "", "");
                else m.AddRow("g" + random.Next(3), random.Next(1, 9).ToString(), "v" + r, "x"); // K repeats, so there are ties
            bool groups = random.Next(2) == 0;
            var order = (groups ? TableOrder.Of("G", "K") : TableOrder.Of("K")) with { LastFirst = random.Next(2) == 0 };
            if (groups && random.Next(3) > 0) order = order with { Separate = new[] { "G" } };
            if (random.Next(2) == 0) m.DeclareRowOrder(order); else m.SetRowOrder(order); // arranged, or left as they are

            for (int i = 0; i < 12; i++)
            {
                int from = random.Next(m.RowCount), to = random.Next(m.RowCount);
                if (from == to || m.GetCell(from, 1) == "" || m.GetCell(to, 1) == "") continue;
                if (m.PickFor(from, to, 2, false).Text is not { } text)
                {
                    refused++;
                    if (order.Separate.Count == 0 || m.GetCell(from, 0) == m.GetCell(to, 0)) { wrong++; first += $" refused {from}>{to}"; }
                    continue;
                }
                picked++;
                m.SetCell(from, 3, "=" + text);
                if (m.GetCell(from, 3) != m.GetCell(to, 2) || !m.SourcesOf(from, 3).SequenceEqual(new[] { new SourceCell(to, 2) }))
                {
                    wrong++;
                    if (first.Length == 0) first = $"{order.Describe()}: row {from} picked {to}: {text} gives {m.GetCell(from, 3)}, not {m.GetCell(to, 2)}";
                }
                m.SetCell(from, 3, "x");
            }
        }
        Check($"pick: {picked} random picks give the cell picked", (wrong, first, picked > 1000, refused > 100), (0, "", true, true));
    }
}