namespace Columnwright;

/// <summary>Validations suggested in the bar: when one is put forward, when not, and that a no is remembered.</summary>
internal static class ValidationGuessTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Kinds();
        Quiet();
        Limits();
        Answers();
        Files();
        Bar();
        Scale();
    }

    /// <summary>A table of a line number and one column, with its order settled.</summary>
    private static GridModel Column(string name, IEnumerable<string> values)
    {
        var m = new GridModel();
        m.AddColumn("Line");
        m.AddColumn(name);
        int line = 0;
        foreach (string value in values) m.AddRow((++line).ToString(), value);
        m.DeclareRowOrder(TableOrder.Of("Line"));
        return m;
    }

    private static IEnumerable<string> Codes(int count, params (int Row, string Value)[] except) =>
        Enumerable.Range(0, count).Select(i => except.Where(e => e.Row == i).Select(e => e.Value).FirstOrDefault("K-" + i));

    private static IEnumerable<string> Cycle(int count, string[] values, params (int Row, string Value)[] except) =>
        Enumerable.Range(0, count).Select(i => except.Where(e => e.Row == i).Select(e => e.Value).FirstOrDefault(values[i % values.Length]));

    private static string Told(GridModel m) => m.SuggestValidation() is { } s
        ? $"{s.Name}: {s.Formula}" + (s.Exceptions.Count > 0 ? " not " + string.Join(",", s.Exceptions) : "") : "nothing";

    private static readonly string[] States = { "new", "open", "shipped" };

    private static void Kinds()
    {
        Check("guess: unique", Told(Column("Sku", Codes(20))), "Each Sku appears once: Sku = \"\" OR COLUMN_COUNT(Sku BY Sku) = 1");
        Check("guess: unique, twice the same", Told(Column("Invoice No", Codes(30, (4, "K-9")))),
            "Each Invoice No appears once: [Invoice No] = \"\" OR COLUMN_COUNT([Invoice No] BY [Invoice No]) = 1 not 4,9");
        Check("guess: unique, blanks don't matter", Told(Column("Sku", Codes(30, (4, ""), (5, "")))).Contains(" not "), false);
        Check("guess: names", Told(Column("Name", Codes(20))).StartsWith("Each Name appears once"), true);

        Check("guess: 0 or more", Told(Column("Qty", Codes(20).Select((_, i) => (i % 7).ToString()))), "Qty is 0 or more: Qty >= 0");
        Check("guess: 0 or more, but one", Told(Column("OnHand", Codes(20).Select((_, i) => i == 6 ? "-3" : (i % 7).ToString()))),
            "OnHand is 0 or more: OnHand >= 0 not 6");
        Check("guess: 0 or more, blanks don't matter", Told(Column("Qty", Codes(30).Select((_, i) => i < 5 ? "" : (i % 7).ToString()))),
            "Qty is 0 or more: Qty >= 0");

        Check("guess: choices", Told(Column("Status", Cycle(20, States))),
            "Status is new, open or shipped: Status = \"\" OR Status = \"new\" OR Status = \"open\" OR Status = \"shipped\"");
        Check("guess: choices, one mistyped", Told(Column("Status", Cycle(20, States, (7, "shiped")))).EndsWith(" not 7"), true);
        Check("guess: choices, numbers in order", Told(Column("Priority", Cycle(20, new[] { "3", "1", "2" }))),
            "Priority is 1, 2 or 3: Priority = \"\" OR Priority = 1 OR Priority = 2 OR Priority = 3");
        Check("guess: choices, capitals and blanks don't matter", Told(Column("Status", Cycle(30, States, (7, "OPEN"), (8, "")))).Contains(" not "), false);
        Check("guess: choices, quotes", Told(Column("Size", Cycle(20, new[] { "5\"", "7\"" }))),
            "Size is 5\" or 7\": Size = \"\" OR Size = \"5\"\"\" OR Size = \"7\"\"\"");

        // What is suggested is what the validation then says.
        var m = Column("Sku", Codes(40, (4, "K-9")));
        var asked = m.SuggestValidation()!;
        m.DefineValidation(asked.Name, asked.Formula);
        Check("guess: the validation finds the same rows",
            string.Join(",", m.GetValidationReport().Failures.Single().Rows), string.Join(",", asked.Exceptions));
    }

    private static void Quiet()
    {
        Check("quiet: too few rows", Told(Column("Sku", Codes(19))), "nothing");
        Check("quiet: too few filled", Told(Column("Sku", Codes(30).Select((c, i) => i < 15 ? c : ""))), "nothing");
        Check("quiet: values say so, the name doesn't", Told(Column("Remark", Codes(30))), "nothing");
        Check("quiet: name says so, the values don't", Told(Column("Country code", Cycle(30, new[] { "US", "NL" }))), "nothing");
        Check("quiet: a phone number", Told(Column("Phone number", Codes(30))), "nothing");
        Check("quiet: several below 0", Told(Column("Qty", Codes(30).Select((_, i) => (i % 7 - 1).ToString()))), "nothing");
        Check("quiet: a price that is text", Told(Column("Price", Codes(30))), "nothing");
        Check("quiet: a rare value may be right", Told(Column("Status", Cycle(20, States, (7, "returned")))), "nothing");
        Check("quiet: many choices", Told(Column("Type", Cycle(30, "a b c d e f g".Split(' ')))), "nothing");
        Check("quiet: always the same", Told(Column("Status", Cycle(30, new[] { "open" }))), "nothing");

        var m = Column("Sku", Codes(30));
        m.DeclareRowOrder(TableOrder.Of("Sku"));
        Check("quiet: the order says it already", Told(m), "nothing");
        m = Column("Qty", Codes(30).Select((_, i) => i.ToString()));
        m.SetColumnRules(1, "=Line * 2", null, keepExceptions: false);
        Check("quiet: calculated", Told(m), "nothing");
        m = Column("Qty", Codes(30).Select((_, i) => i.ToString()));
        m.DefineValidation("Not too many", "Qty < 100");
        Check("quiet: has a validation", Told(m), "nothing");
        Check("quiet: nothing in it", Told(new GridModel()), "nothing");
    }

    private static GridModel Several(int rows, params string[] names)
    {
        var m = new GridModel();
        m.AddColumn("Line");
        foreach (string name in names) m.AddColumn(name);
        for (int r = 1; r <= rows; r++) m.AddRow(Enumerable.Repeat(r.ToString(), names.Length + 1).ToArray());
        m.DeclareRowOrder(TableOrder.Of("Line"));
        return m;
    }

    private static void Limits()
    {
        var names = Enumerable.Range(1, 12).Select(i => $"C{i} Qty").ToArray();
        // 20 rows of 13 columns: ln 260 = 5.6
        foreach (bool yes in new[] { true, false })
        {
            var m = Several(20, names);
            int asked = 0;
            while (m.SuggestValidation() is { } s && asked < 50)
            {
                asked++;
                if (yes) m.DefineValidation(s.Name, s.Formula); else m.DeclineValidation(s);
            }
            Check($"limit: ln of the filled cells, {(yes ? "yes" : "no")} each time", asked, 6);
        }

        var two = Several(30, "Qty", "Price");
        Check("order: from the left", two.SuggestValidation()!.Name, "Qty is 0 or more");
        two.SetCell(3, 2, "-1");
        Check("order: first where a row doesn't fit", two.SuggestValidation()!.Name, "Price is 0 or more");
        two.SetCell(3, 2, "1");
        Check("order: and back when it is corrected", two.SuggestValidation()!.Name, "Qty is 0 or more");
    }

    private static void Answers()
    {
        var m = Several(30, "Qty", "Price");
        m.DeclineValidation(m.SuggestValidation()!);
        Check("no: on to the next", m.SuggestValidation()!.Name, "Price is 0 or more");
        Check("no: changes nothing else", (m.ValidationDefinitions.Count, m.GetCell(2, 1)), (0, "3"));
        m.RenameColumn(1, "Quantity");
        Check("no: stays when the column is renamed", m.SuggestValidation()!.Name, "Price is 0 or more");
        m.SetColumnRules(1, null, "1");
        m.SetColumnFormat(1, ColumnFormat.Currency("$"));
        Check("no: stays when the column is changed", m.Columns[1].Declined, GridModel.NotNegativeKind);
        Check("no: is copied with the table, as for undo", m.Clone().Columns[1].Declined, GridModel.NotNegativeKind);
        m.SetDeclinedValidations(1, null);
        Check("no: taken back", m.SuggestValidation()!.Name, "Quantity is 0 or more");

        var both = Column("Status code", Codes(30));
        both.DeclineValidation(both.SuggestValidation()!);
        both.DeclineValidation(new SuggestedValidation(1, GridModel.ChoicesKind, "", "", Array.Empty<int>()));
        Check("no: twice in a column", both.Columns[1].Declined, "unique, choices");
    }

    private static void Files()
    {
        var m = Several(30, "Qty", "Price");
        m.DeclineValidation(m.SuggestValidation()!);
        string text = GridTomlSerializer.Serialize(m);
        Check("no: in the text", text.Contains("Qty = { declined = \"not negative\" }"), true);
        Check("no: read from the text", GridTomlSerializer.Deserialize(text, null).Columns[1].Declined, GridModel.NotNegativeKind);

        m.SetColumnFormat(1, ColumnFormat.Currency("$"));
        string path = Path.Combine(Path.GetTempPath(), $"columnwright-declined-{Guid.NewGuid():N}.clrs");
        try
        {
            SqliteTableStore.Save(path, new[] { new TableEntry("T", m) }, true);
            var loaded = SqliteTableStore.Load(path)[0].Model;
            Check("no: saved", (loaded.Columns[1].Declined, loaded.Columns[1].Format?.Type, loaded.Columns[2].Declined),
                (GridModel.NotNegativeKind, "currency", (string?)null));
            Check("no: still no after opening", loaded.SuggestValidation()!.Name, "Price is 0 or more");
        }
        finally
        {
            System.Data.SQLite.SQLiteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private static void Bar()
    {
        string Bar(GridModel m, bool editing = false) => OrderStatus.Of(m, editing).ToString();

        var m = Several(30, "Qty");
        Check("bar: asks", Bar(m), "Order ↑Line [Change] Qty is 0 or more? [Yes] [No] [Other]");
        Check("bar: the tip has the formula", OrderStatus.Of(m, false).Tip.Contains("Yes adds the validation Qty >= 0."), true);
        m.SetCell(6, 1, "-2");
        Check("bar: with the row", Bar(m), "Order ↑Line [Change] Qty is 0 or more? [Not in row 7] [Yes] [No] [Other]");
        Check("bar: also while a row is filled in", Bar(m, true).Contains("[Not in row 7]"), true);
        m.View.Sort(1, false);
        Check("bar: not while sorted", Bar(m).Contains('?'), false);
        m.View.Clear();
        m.SetCell(6, 0, "50");
        Check("bar: not while rows are out of place", Bar(m).Contains('?'), false);
        m.SetCell(6, 0, "6");
        Check("bar: nor while the order is left open", Bar(m).Contains('?'), false);

        m = new GridModel();
        m.AddColumn("Date");
        m.AddColumn("Qty");
        for (int i = 0; i < 25; i++) m.AddRow($"2025-01-{i + 1:00}", "1");
        Check("bar: the order comes first", Bar(m), "Order ↑Date? [Yes] [Other]");
    }

    private static void Scale()
    {
        var m = new GridModel();
        m.BeginUpdate();
        foreach (string name in new[] { "Line", "Sku", "Qty", "Status" }) m.AddColumn(name);
        for (int i = 0; i < 50_000; i++) m.AddRow(i.ToString(), "K-" + i, (i % 9).ToString(), States[i % 3]);
        m.SetRowOrder(TableOrder.Of("Line"));
        m.EndUpdate();
        m.SuggestValidation();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 5; i++)
        {
            m.SetCell(i, 2, "8");
            m.SuggestValidation();
        }
        Console.WriteLine($"  (a suggestion for 50,000 rows after an edit: {watch.ElapsedMilliseconds / 5} ms)");
        Check("scale: 50,000 rows", watch.ElapsedMilliseconds < 5000, true);
    }
}
