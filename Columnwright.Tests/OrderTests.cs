namespace Columnwright;

/// <summary>The order declared for a table: keeping rows in it, formulas that follow it, guessing it and saving it.</summary>
internal static class OrderTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Keys();
        Arranging();
        Formulas();
        Groups();
        RowNumbers();
        Columns();
        Problems();
        Guesses();
        Text();
        Files();
        Changes();
        Bar();
        Proposals();
        Examples();
        Pasting();
        Samples();
        RandomTables();
        Scale();
    }

    private static GridModel Sheet(string columns, params string[] rows)
    {
        var model = new GridModel();
        foreach (string column in columns.Split(',')) model.AddColumn(column);
        foreach (string row in rows) model.AddRow(row.Split(','));
        return model;
    }

    private static string Shown(GridModel m, int column = 0) =>
        string.Join("|", Enumerable.Range(0, m.RowCount).Select(r => m.GetCell(r, column)));

    private static string Told(OrderGuess? guess) => guess == null ? "nothing" : (guess.Sure ? "" : "maybe ") + guess.Order.Describe();

    private static void Keys()
    {
        string Sorted(params string[] values)
        {
            var m = Sheet("K", values);
            m.View.Sort(0, false);
            return string.Join("|", Enumerable.Range(0, m.View.Count).Select(v => m.GetCell(m.View.ModelRow(v), 0)));
        }
        Check("names: months", Sorted("March", "January", "April", "february"), "January|february|March|April");
        Check("names: short months", Sorted("Dec", "Sept", "May", "Jan."), "Jan.|May|Sept|Dec");
        Check("names: weekdays", Sorted("Fri", "Mon", "Sun", "Wed"), "Mon|Wed|Fri|Sun");
        Check("names: a mistake goes last, the rest stay months", Sorted("March", "Januray", "April", "January"), "January|March|April|Januray");
        Check("names: month and year", Sorted("Jan 2026", "Dec 2025", "Feb 2025", "Mar 2025"), "Feb 2025|Mar 2025|Dec 2025|Jan 2026");
        Check("names: quarters", Sorted("Q1 2026", "Q4 2025", "Q2 2025"), "Q2 2025|Q4 2025|Q1 2026");
        Check("names: other words stay alphabetical", Sorted("Martha", "April", "Bob"), "April|Bob|Martha");

        var m = Sheet("Month,V,out", "March,3,", "January,1,", "February,2,");
        for (int r = 0; r < 3; r++) m.SetCell(r, 2, "=LAG(V ORDER BY Month)");
        Check("names: in ORDER BY", Shown(m, 2), "2||1");
    }

    private static void Arranging()
    {
        var m = Sheet("Year,V", "3,c", "1,a", "", "2,b", "");
        m.SetRowHeight(0, 40);
        Check("arrange: undeclared, nothing moves", m.ArrangeRows(), false);
        m.DeclareRowOrder(TableOrder.Of("year"));
        Check("arrange: in order, unused rows last", Shown(m, 1), "a|b|c||");
        Check("arrange: the name as the column has it", m.RowOrder!.By[0], "Year");
        Check("arrange: heights go along", m.GetRowHeight(2), 40);
        Check("arrange: once is enough", m.ArrangeRows(), false);

        // A late row goes to its place when it is complete.
        int late = m.AddRow("1.5", "late");
        Check("place: counted without the row", m.PlaceOf(late), 1);
        m.MoveRow(late, 1);
        Check("place: moved", Shown(m), "1|1.5|2|3||");
        Check("place: stays there", m.PlaceOf(1), 1);
        m.MoveRow(1, late);
        Check("place: and back", Shown(m), "1|2|3|||1.5");
        m.SetCell(late, 0, "");
        Check("place: not without its year", m.PlaceOf(late), late);
        m.SetCell(late, 0, "9");
        Check("place: after the last one, not the unused rows", m.PlaceOf(late), 3);
        m.MoveRow(late, 3);
        m.SetCell(0, 0, "7");
        Check("place: down the table", m.PlaceOf(0), 2);

        m = Sheet("Year,Month", "2025,February", "2024,December", "2025,January", "2024,March");
        m.DeclareRowOrder(TableOrder.Of("Year", "Month"));
        Check("two columns", Shown(m, 1), "March|December|January|February");
        m.DeclareRowOrder(TableOrder.Of("Year", "Month") with { LastFirst = true });
        Check("last first", Shown(m, 1), "February|January|December|March");
        m.DeclareRowOrder(TableOrder.Of("Year", "Month") with { First = "April" });
        Check("a year from April", Shown(m, 1), "December|March|January|February");

        m = Sheet("Account,Date", "B,2", "A,1", "B,1", "A,3");
        m.DeclareRowOrder(new TableOrder { By = new[] { "Account", "Date" }, Separate = new[] { "Account" }, LastFirst = true });
        Check("last first: the groups keep their order", Shown(m) + " " + Shown(m, 1), "A|A|B|B 3|1|2|1");

        // A sorted and filtered view goes on showing the same rows.
        m = Sheet("K,V", "3,x", "1,y", "2,x");
        m.View.Filter(1, new[] { "x" });
        m.DeclareRowOrder(TableOrder.Of("K"));
        Check("view: filter kept", string.Join("|", Enumerable.Range(0, m.View.Count).Select(v => m.GetCell(m.View.ModelRow(v), 0))), "2|3");

        Check("refused: no such column", m.CheckRowOrder(TableOrder.Of("Z")), "There is no column 'Z'.");
        Check("refused: twice", m.CheckRowOrder(TableOrder.Of("K", "k")), "The same column is named twice.");
        Check("refused: not a month", m.CheckRowOrder(TableOrder.Of("K") with { First = "Foo" }), "'Foo' is not the name of a month or a weekday.");
        m.AddColumn("ID");
        Check("refused: IDs", m.CheckRowOrder(TableOrder.Of("ID"))!.StartsWith("The ID column says nothing"), true);
        var c = Sheet("P,Q,V", "=LAG(P),=P + 1,1", ",,2");
        Check("refused: a column that needs an order", c.CheckRowOrder(TableOrder.Of("P"))!.Contains("calculated from other rows"), true);
        Check("refused: and what is built on it", c.CheckRowOrder(TableOrder.Of("Q"))!.Contains("calculated from other rows"), true);
        Check("moves: the fewest", Sheet("K", "1", "2", "9", "3", "4").RowsOutOfPlace(TableOrder.Of("K")), 1);
    }

    private const string Value = "=LAG(Value) - LAG(Depreciation)";

    private static GridModel Balance(params int[] years)
    {
        var m = new GridModel();
        foreach (string column in new[] { "Period", "Value", "Depreciation", "Gift to" }) m.AddColumn(column);
        foreach (int y in years) m.AddRow("Year " + y, y == 1 ? "1000" : Value, "=Value * 0.2", "");
        return m;
    }

    private static void Formulas()
    {
        // The declining balance, with nothing said in the formulas.
        var m = Balance(1, 2, 3, 4);
        Check("formulas: refused until declared", m.GetCell(1, 1), "#CYCLE!");
        Check("formulas: says where to declare", m.GetCellError(1, 1)!.Contains("the table needs an order"), true);
        Check("formulas: who needs it", string.Join(",", m.FunctionsInTableOrder()), "LAG");
        m.DeclareRowOrder(m.GuessRowOrder()!.Order);
        Check("formulas: declared", Shown(m, 1), "1000|800|640|512");
        Check("formulas: nobody needs it now", m.FunctionsInTableOrder().Count, 0);

        // Declared, but the rows not yet moved: the answers already are what they should be.
        m = Balance(4, 1, 3, 2);
        m.SetRowOrder(TableOrder.Of("Period"));
        Check("formulas: not by where rows are", Shown(m, 1), "512|1000|640|800");
        m.View.Sort(0, true);
        Check("formulas: nor by how they are shown", Shown(m, 1), "512|1000|640|800");
        m.SetRowOrder(null);
        Check("formulas: taken back", m.GetCell(0, 1), "#CYCLE!");

        m = Sheet("Day,Region,V,out", "1,E,1,", "2,W,2,", "3,E,4,", "4,W,8,");
        m.SetRowOrder(TableOrder.Of("Day") with { LastFirst = true });
        m.ArrangeRows();
        string Out(string formula)
        {
            for (int r = 0; r < m.RowCount; r++) m.SetCell(r, 3, formula);
            return Shown(m, 3);
        }
        Check("last first: previous is the earlier one", Out("=LAG(V)"), "4|2|1|");
        Check("last first: running total", Out("=RUNNING_SUM(V)"), "15|7|3|1");
        Check("last first: FIRST and LAST", Out("=FIRST(V) || LAST(V)"), "18|18|18|18");
        Check("own BY", Out("=RUNNING_SUM(V BY Region)"), "10|5|2|1");
        Check("own ORDER BY", Out("=RUNNING_SUM(V ORDER BY V DESC)"), "8|12|14|15");
        Check("totals", Out("=COLUMN_SUM(V)"), "15|15|15|15");
        m.SetFunctionDefinitions(new[] { KeyValuePair.Create("Change", "x => x - LAG(x, 1, x)") });
        Check("custom function", Out("=Change(V)"), "4|2|1|0");
        m.SetFunctionDefinitions(new[] { KeyValuePair.Create("Bal", "x, add => LAG(x, 1, 0) + add") });
        Check("custom function that builds on itself", Out("=Bal(out, V)"), "15|7|3|1");
        Check("mixed with the same order said", Out("=LAG(out, 1, 0 ORDER BY Day) + LAG(V, 1, 0)"), "7|3|1|0");
        Check("mixed with another", Out("=LAG(out, 1, 0 ORDER BY Region) + LAG(out, 1, 0)"), "#CYCLE!|#CYCLE!|#CYCLE!|#CYCLE!");

        // The order is worked out from a formula that works itself out from the order.
        m = Sheet("Day,V,out", "1,5,", "2,6,");
        m.SetRowOrder(TableOrder.Of("Day"));
        m.SetCell(1, 0, "=LAG(V)");
        m.SetCell(1, 2, "=LAG(V)");
        Check("a key that needs the order", m.GetCell(1, 2), "#CYCLE!");
    }

    private static void Groups()
    {
        var m = Sheet("Account,Date,V,out", "B,1,1,", "B,2,2,", "A,1,4,", "A,2,8,");
        for (int r = 0; r < 4; r++) m.SetCell(r, 3, "=RUNNING_SUM(V)");
        m.DeclareRowOrder(new TableOrder { By = new[] { "Account", "Date" }, Separate = new[] { "Account" } });
        Check("groups: start over", Shown(m, 3), "4|12|1|3");
        m.DeclareRowOrder(TableOrder.Of("Account", "Date"));
        Check("groups: go on", Shown(m, 3), "4|12|13|15");
        var boundary = m.OrderBoundary(m.RowOrder!, new[] { "Account" });
        Check("groups: where to ask", $"{boundary?.Row} < {boundary?.Before}", "B 1 < A 2");

        // Entries of several accounts mixed, by date: the account need not be one of the columns gone by.
        m.DeclareRowOrder(new TableOrder { By = new[] { "Date" }, Separate = new[] { "Account" } });
        Check("mixed: rows by date", Shown(m, 1), "1|1|2|2");
        Check("mixed: each account on its own", Shown(m, 0) + " " + Shown(m, 3), "A|B|A|B 4|1|12|3");
        Check("mixed: no two are the same", m.OrderProblems().Count, 0);
        for (int r = 0; r < 4; r++) m.SetCell(r, 3, "=LAG(out, 1, 0) + V");
        Check("mixed: building on itself", Shown(m, 3), "4|1|12|3");

        var two = Sheet("A,B,N,out", "1,11,1,1", "11,1,1,1", "1,11,2,1");
        two.SetRowOrder(new TableOrder { By = new[] { "A", "B", "N" }, Separate = new[] { "A", "B" } });
        for (int r = 0; r < 3; r++) two.SetCell(r, 3, "=ROW_NUMBER()");
        Check("groups: by two columns", Shown(two, 3), "1|1|2");
    }

    private static void RowNumbers()
    {
        var m = Sheet("Item,V", "pear,1", "apple,2", "fig,3", "");
        m.DeclareRowOrder(new TableOrder { By = new[] { m.NewRowNumberName() }, Numbered = true });
        Check("numbers: as entered", Shown(m) + " " + Shown(m, 1), "1|2|3| pear|apple|fig|");
        m.SetCell(3, 1, "plum");
        m.ApplyDefaults(3);
        Check("numbers: the next one", m.GetCell(3, 0), "4");
        m.InsertRow(1, "", "kiwi");
        m.ApplyDefaults(1);
        Check("numbers: between two", Shown(m), "1|1.5|2|3|4");
        m.InsertRow(0, "", "nut");
        m.ArrangeRows();
        Check("numbers: above the first", Shown(m, 1), "nut|pear|kiwi|apple|fig|plum");
        m.AddRow("", "x");
        m.AddRow("", "y");
        m.ArrangeRows();
        Check("numbers: several missing", Shown(m), "0.5|1|1.5|2|3|4|5|6");
        m.DeclareRowOrder(m.RowOrder!);
        Check("numbers: tidied when declared again", Shown(m), "1|2|3|4|5|6|7|8");
        m.SetCell(7, 0, "1.5");
        m.ArrangeRows();
        Check("numbers: can be changed to move a row", Shown(m, 1), "nut|y|pear|kiwi|apple|fig|plum|x");

        m = Sheet("Date,V", "2025-01-02,a", "2025-01-02,b", "2025-01-03,c");
        m.DeclareRowOrder(m.GuessRowOrder()!.Order);
        Check("numbers: within a date", m.RowOrder!.Describe(), "Date, then the order entered (Row)");
        m.AddRow("", "2025-01-02", "late");
        m.ArrangeRows();
        Check("numbers: a late entry goes last in its date", Shown(m, 2), "a|b|late|c");

        m = Sheet("Date,V", "2025-01-03,c", "2025-01-02,b", "2025-01-02,a");
        m.DeclareRowOrder(m.GuessRowOrder()!.Order);
        Check("numbers: the newest first", Shown(m) + " " + Shown(m, 2), "3|2|1 c|b|a");
        var taken = Sheet("Row,Row 2", "x,y");
        Check("numbers: a free name", taken.NewRowNumberName(), "Row 3");
    }

    private static void Columns()
    {
        var m = Sheet("Year,Month,V", "1,2,a", "1,1,b");
        m.DeclareRowOrder(new TableOrder { By = new[] { "Year", "Month" }, Separate = new[] { "Year" } });
        m.RenameColumn(0, "Fiscal year");
        Check("renamed", m.RowOrder!.Describe(), "Fiscal year, then Month, starting over for each Fiscal year");
        m.RemoveColumn(0);
        Check("dropped: one of two", m.RowOrder!.Describe(), "Month");
        m.RemoveColumn(0);
        Check("dropped: the last", m.RowOrder, null);

        m = Sheet("V", "a", "b");
        m.DeclareRowOrder(new TableOrder { By = new[] { "V", "Row" }, Numbered = true });
        var copy = m.Clone();
        Check("copied", copy.RowOrder, m.RowOrder);
        m.RemoveColumn(0);
        Check("dropped: the row numbers", (m.RowOrder!.Describe(), m.RowNumberColumn, copy.RowNumberColumn), ("V", -1, 0));
    }

    private static void Problems()
    {
        var m = Sheet("Year,Month,V", "1,1,a", "1,1,b", "1,,c", "2,1,d", "");
        m.SetRowOrder(TableOrder.Of("Year", "Month"));
        Check("problems", string.Join("; ", m.OrderProblems().Select(p => p.Text)), "Rows 1 and 2 have the same Year and Month; Row 3 has no Month");
        m.SetCell(1, 1, "2");
        m.SetCell(2, 1, "3");
        Check("problems: solved", m.OrderProblems().Count, 0);
    }

    private static void Guesses()
    {
        string Guess(string columns, params string[] rows) => Told(Sheet(columns, rows).GuessRowOrder());

        Check("guess: too little", Guess("Year", "1"), "nothing");
        Check("guess: the example", Told(Balance(1, 2, 3).GuessRowOrder()), "Period");
        Check("guess: a date, not the amount that rises too", Guess("Amount,Date", "1,2025-01-01", "2,2025-01-05", "3,2025-02-01"), "Date");
        Check("guess: year and month", Guess("Year,Month,V", "2024,November,5", "2024,December,3", "2025,January,4", "2025,February,9"), "Year, then Month");
        Check("guess: a year from April", Guess("Year,Month,V", "24,November,5", "24,January,3", "24,March,3", "25,April,4", "25,May,9"),
            "Year, then Month, from April");
        Check("guess: months alone", Guess("Month,V", "Jul,5", "Aug,3", "Dec,1", "Jan,9"), "Month, from July");
        Check("guess: accounts start over", Guess("Account,Date,V", "Joint,2025-01-01,5", "Joint,2025-01-02,1", "Savings,2025-01-01,5", "Savings,2025-01-03,5"),
            "Account, then Date, starting over for each Account");
        Check("guess: lines of an invoice", Guess("Invoice,Line,V", "a1,1,5", "a1,2,1", "a2,1,5", "a2,2,3"),
            "Invoice, then Line, starting over for each Invoice");
        Check("guess: three", Guess("Region,Year,Month,V", "E,1,1,3", "E,1,2,8", "E,2,1,3", "W,1,1,5"),
            "Region, then Year, then Month, starting over for each Region");
        Check("guess: a ledger with several entries a day", Guess("Date,Payee,V", "2025-01-01,x,5", "2025-01-01,b,1", "2025-01-03,m,7"),
            "Date, then the order entered (Row)");
        Check("guess: newest first", Guess("Date,V", "2025-03-01,5", "2025-02-01,1", "2025-01-01,7"), "Date, last first");
        Check("guess: names in order", Guess("Name,V", "ann,5", "bob,9", "cid,7"), "Name");
        Check("guess: names in no order", Guess("Name,V", "cid,5", "bob,9", "ann,12", "dan,3"), "maybe Name");
        Check("guess: one out of place", Guess("Year,V", "1,5", "2,9", "3,2", "5,2", "4,2", "6,1"), "Year");
        Check("guess: by its name", Guess("V,Date", "5,2025-03-01", "9,2025-01-01", "7,2025-02-01"), "maybe Date");
        Check("guess: two rows of the names", Guess("Year,Month", "2,1", "1,5"), "maybe Year");
        Check("guess: a formula is not entered", Guess("Total,Name", "=1,b", "=2,a", "=3,c"), "maybe Name");

        // Row numbers are the last resort: columns come first, as many as it takes to tell the rows apart.
        Check("guess: a second column where the first repeats", Guess("Item,V", "pen,3", "axe,1", "pen,2"), "maybe Item, then V");
        Check("guess: a label rather than a number", Guess("Price,Item", "3,pen", "1,axe", "2,fig"), "maybe Item");
        Check("guess: dates that repeat, in no order", Guess("Payee,Date,V", "x,2025-01-03,5", "a,2025-01-01,1", "b,2025-01-03,7"), "maybe Date, then Payee");
        Check("guess: three columns", Guess("A,B,C", "y,q,2", "x,q,2", "x,p,2", "x,q,1"), "maybe A, then B, then C");
        Check("guess: only numbers", Guess("V,W", "3,1", "1,1", "2,1"), "maybe V");
        Check("guess: rows that are the same", Guess("Item,V", "pen,3", "axe,1", "pen,3"), "maybe Item, then the order entered (Row)");
        Check("guess: nothing to go by", Guess("Item,V", "pen,1", "pen,1", "pen,1"), "maybe the order entered (Row)");
        Check("guess: gaps in every column", Guess("Item,V", "pen,", ",1", "axe,2"), "maybe the order entered (Row)");
        Check("guess: the same while a row is filled in", Guess("Item,V", "pen,3", "axe,1", "pen,2", "pen,"), "maybe Item, then V");
        Check("guess: many columns, all needed for nothing", Guess("A,B,C,D,E,F,G,H,I,J", "b,b,b,b,b,b,b,b,b,b", "a,a,a,a,a,a,a,a,a,a", "b,b,b,b,b,b,b,b,b,b"),
            "maybe A, then the order entered (Row)");

        var pulled = Sheet("K,V", "2,a", "1,b");
        pulled.External = new ExternalSource { Order = new[] { "V" } };
        Check("guess: what the source is ordered by", Told(pulled.GuessRowOrder()), "V");
    }

    private static void Text()
    {
        var order = new TableOrder { By = new[] { "Acc \"x\"", "Date" }, Separate = new[] { "Acc \"x\"" }, LastFirst = true, First = "April", Numbered = true };
        var m = Sheet("Acc \"x\",Date", "a,1");
        m.SetRowOrder(order);
        string text = GridTomlSerializer.Serialize(m);
        Check("text: there and back", GridTomlSerializer.Deserialize(text).RowOrder, order);
        Check("text: the same again", GridTomlSerializer.Serialize(GridTomlSerializer.Deserialize(text)), text);
        m.SetRowOrder(TableOrder.Of("Date"));
        Check("text: as short as it can be", GridTomlSerializer.Serialize(m).StartsWith("[order]\r\nby = [\"Date\"]\r\n\r\n[[rows]]"), true);

        string Fails(string section)
        {
            try { return "read: " + GridTomlSerializer.Deserialize(section + "\n[[rows]]\nA = \"1\"").RowOrder?.Describe(); }
            catch (Exception ex) { return GridTomlSerializer.FormatErrorMessage(ex); }
        }
        Check("text: one column without a list", Fails("[order]\nby = \"A\""), "read: A");
        Check("text: an unknown column", Fails("[order]\nby = [\"B\"]").Contains("There is no column 'B'."), true);
        Check("text: an unknown setting", Fails("[order]\nby = [\"A\"]\nbuy = 1").Contains("no setting called 'buy'"), true);
        Check("text: no columns", Fails("[order]\nshown = \"last first\"").Contains("Name at least one column."), true);
        Check("text: a wrong word", Fails("[order]\nby = [\"A\"]\nshown = \"up\"").Contains("last first"), true);
        Check("text: numbered is yes or no", Fails("[order]\nby = [\"A\"]\nnumbered = \"x\"").Contains("true or false"), true);
        Check("text: a table of rows called order", Fails("").StartsWith("read:"), true);
    }

    private static void Files()
    {
        string dir = Directory.CreateTempSubdirectory("order-tests").FullName;
        try
        {
            var m = Balance(3, 1, 4, 2);
            m.DeclareRowOrder(TableOrder.Of("Period"));
            var plain = Sheet("K", "b", "a");
            var tables = new[] { new TableEntry("T", m), new TableEntry("Plain", plain) };

            string path = Path.Combine(dir, "a.clrs");
            SqliteTableStore.Save(path, tables, overwriteTarget: true);
            var loaded = SqliteTableStore.Load(path);
            Check("file: the order comes back", loaded[0].Model.RowOrder, m.RowOrder);
            Check("file: and no other", loaded[1].Model.RowOrder, null);

            // Whatever becomes of the order of the rows in the file, the table is as declared.
            using (var connection = SqliteTableStore.OpenConnection(path))
            {
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE x AS SELECT * FROM T ORDER BY Period DESC; DELETE FROM T; INSERT INTO T SELECT * FROM x; DROP TABLE x";
                command.ExecuteNonQuery();
            }
            loaded = SqliteTableStore.Load(path);
            Check("file: rows shuffled by another program", Shown(loaded[0].Model) + " " + Shown(loaded[0].Model, 1), "Year 1|Year 2|Year 3|Year 4 1000|800|640|512");

            m.SetRowOrder(null);
            SqliteTableStore.Save(path, tables, overwriteTarget: false);
            Check("file: taken back", SqliteTableStore.Load(path)[0].Model.RowOrder, null);

            m.SetRowOrder(TableOrder.Of("Period"));
            string archive = Path.Combine(dir, "a.clrz");
            TomlArchiveStore.Save(archive, tables);
            Check("archive: the order comes back", TomlArchiveStore.Load(archive)[0].Model.RowOrder, m.RowOrder);

            // A table with a key of its own is read in the order it was written, not that of the key.
            using (var connection = SqliteTableStore.OpenConnection(path))
            {
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE W (rowid TEXT, V TEXT); INSERT INTO W VALUES ('9', 'a'), ('1', 'b'); " +
                    "CREATE TABLE N (K TEXT PRIMARY KEY, V TEXT) WITHOUT ROWID; INSERT INTO N VALUES ('2', 'x'), ('1', 'y'); " +
                    "CREATE INDEX i ON W (rowid, V)";
                command.ExecuteNonQuery();
            }
            loaded = SqliteTableStore.Load(path);
            Check("file: a column called rowid", Shown(loaded.Single(t => t.Name == "W").Model, 1), "a|b");
            Check("file: a table without rowids", loaded.Single(t => t.Name == "N").Model.RowCount, 2);

            // Rows that go by a link go by the name of the row it leads to.
            var people = Sheet("Name,ID", "Zoe,1", "Ann,2");
            var visits = Sheet("Who,ID", "1,v1", "2,v2");
            visits.SetColumnFormat(0, new ColumnFormat(ColumnFormat.LinkType, "People"));
            visits.SetRowOrder(TableOrder.Of("Who"));
            for (int r = 0; r < 2; r++) visits.InsertColumn(2 + r, "c" + r);
            for (int r = 0; r < 2; r++) visits.SetCell(r, 2, "=ROW_NUMBER()");
            SqliteTableStore.Save(path, new[] { new TableEntry("People", people), new TableEntry("Visits", visits) }, overwriteTarget: true);
            var back = SqliteTableStore.Load(path)[1].Model;
            Check("file: by the name of a linked row", Shown(back) + " " + Shown(back, 2), "2|1 1|2");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static void Changes()
    {
        // A pull puts its rows in the declared order, and there is nothing to warn about.
        var m = Sheet("K,V,Sum,ID", "1,10,=RUNNING_SUM(V),a", "3,30,=RUNNING_SUM(V),b");
        m.External = new ExternalSource { Source = "x", Format = "csv", Key = new[] { "K" } };
        var tables = new[] { new TableEntry("T", m) };
        m.DeclareRowOrder(TableOrder.Of("K"));
        var pulled = ExternalPull.Apply(tables, "T", "K,V\n4,40\n2,20\n3,31\n");
        Check("pull: in order", pulled.Error ?? Shown(pulled.Model!), "1|2|3|4");
        Check("pull: nothing to warn about", pulled.Warning, null);

        m = Sheet("K,V,ID", "1,10,a", "3,30,b");
        m.DeclareRowOrder(TableOrder.Of("K"));
        tables = new[] { new TableEntry("T", m) };
        var edited = AiEdits.Run(tables, "```toml\n[[edit]]\nop = \"add\"\ntable = \"T\"\n[edit.cells]\nK = \"2\"\n\n[[edit]]\nop = \"set_order\"\ntable = \"T\"\nby = [\"K\"]\nlast_first = true\n# end of edits\n```");
        Check("AI: errors", string.Join("; ", edited.Errors), "");
        Check("AI: in the order it set", edited.Tables == null ? "none" : Shown(edited.Tables[0].Model), "3|2|1");
        Check("AI: yours is as it was", Shown(m), "1|3");
    }

    /// <summary>Formulas that rely on the declared order give the same whichever way the rows are stored.</summary>
    /// <summary>What the bar above the grid says and offers.</summary>
    private static void Bar()
    {
        // "! " when urgent, (notes), [links].
        string Told(GridModel m, bool editing = false) => OrderStatus.Of(m, editing).ToString();

        var m = Sheet("Period,V", "", "");
        Check("bar: nothing entered", Told(m), "Order not set [Choose]");
        Check("bar: suggested by name before there are rows", m.SuggestRowOrder().Describe(), "Period");
        m = Balance(1, 2, 3);
        Check("bar: asks, with the formulas", Told(m),
            "! Order ↑Period? [Yes] [Other] (LAG depends on it)");
        m.DeclareRowOrder(OrderStatus.Of(m, false).Order!);
        Check("bar: chosen", Told(m), "Order ↑Period [Change]");

        m.View.Sort(3, false);
        Check("bar: sorted", Told(m), "Calculated by ↑Period Shown by ↑Gift to [Clear sort] [Keep this order]");
        m.View.Sort(1, false);
        Check("bar: sorted by a result that needs an order", Told(m), "Calculated by ↑Period Shown by ↑Value ↑Gift to [Clear sort]");
        m.View.Sort(1, true);
        Check("bar: sorted the other way", Told(m), "Calculated by ↑Period Shown by ↓Value ↑Gift to [Clear sort]");
        m.View.Clear();

        m.SetCell(0, 0, "Year 9");
        Check("bar: while the row is filled in", Told(m, editing: true), "Order ↑Period [Change]");
        Check("bar: a row out of place", Told(m), "Order ↑Period [Change] (One row out of place) [Put in order]");
        m.SetCell(0, 0, "Year 2");
        Check("bar: the same twice", Told(m),
            "! Order ↑Period [Change] (Rows 1 and 2 have the same Period) [Show]");
        m.DeclareRowOrder(TableOrder.Of("Gift to", "Period") with { Separate = new[] { "Gift to" }, LastFirst = true });
        Check("bar: groups, last first", Told(m, editing: true), "Order per Gift to ↓Period [Change]");

        m = Balance(1, 2, 3);
        m.DeclareRowOrder(TableOrder.Of("Period") with { LastFirst = true });
        m.View.Sort(3, false);
        Check("bar: calculated upwards, whichever way it is shown", Told(m), "Calculated by ↑Period Shown by ↑Gift to [Clear sort] [Keep this order]");
        m = Sheet("Item,V", "pen,3", "axe,1");
        m.DeclareRowOrder(TableOrder.Of("Item"));
        m.View.Sort(1, false);
        Check("bar: sorted, where no formula minds", Told(m), "Order ↑Item Sorted for now by ↑V [Clear sort] [Keep this order]");

        m = Sheet("Item,V", "pen,3", "axe,1", "pen,2");
        Check("bar: columns before numbers", Told(m), "Order ↑Item ↑V? [Yes] [Other] (One row would move)");
        Check("bar: says how to keep what is there", OrderStatus.Of(m, false).Tip.Contains("choose Other"), true);
        m = Sheet("Item,V", "pen,3", "axe,1", "pen,3");
        Check("bar: numbers for what is left", Told(m), "Order ↑Item then as listed? [Yes] [Other] (One row would move)");
        Check("bar: and says that it adds them", OrderStatus.Of(m, false).Tip.Contains("adds a Row column"), true);
        m = Sheet("Item,V", "pen,1", "pen,1");
        Check("bar: only as listed", Told(m), "Order as listed? [Add a Row column] [Other]");
        m = Sheet("Date,V", "2025-01-01,3", "2025-01-02,1", "2025-01-03,2", "2025-01-09,2", "2025-01-04,2");
        Check("bar: one row that breaks the pattern", Told(m),
            "Order ↑Date? [Yes] [Other] (One row would move)");

        m = Sheet("Account,Date,Month", "A,1,March", "B,2,April", "A,3,May");
        Check("groups: words that recur", string.Join(",", Enumerable.Range(0, 3).Where(m.HoldsGroups)), "0");
        Check("cycle", (m.CycleOf(0)?.Count, m.CycleOf(1)?.Count, m.CycleOf(2)?.Count), ((int?)null, (int?)null, (int?)12));
    }

    /// <summary>What saving proposes, and what sorting by a column and keeping that comes to.</summary>
    private static void Proposals()
    {
        string Saving(string columns, params string[] rows)
        {
            var (order, open) = Sheet(columns, rows).OrderForSaving();
            return (open ? "ask: " : "") + order.Describe();
        }
        Check("saving: in order already", Saving("Name,V", "ann,5", "bob,9", "cid,7"), "Name");
        Check("saving: a guess that moves rows is asked about", Saving("Name,V", "cid,5", "ann,9", "bob,7"), "ask: Name");
        Check("saving: a clear pattern with a row out of place", Saving("Year,V", "1,5", "2,9", "3,2", "5,2", "4,2", "6,1"), "Year");
        Check("saving: nothing but the order entered", Saving("Item,V", "pen,1", "pen,1"), "the order entered (Row)");
        Check("saving: one row", Saving("Item,V", "pen,1"), "Item");

        var ranked = Sheet("Name,V", "cid,5", "ann,9", "bob,7");
        ranked.DeclareRowOrder(ranked.OrderAsListed());
        Check("saving: as listed moves nothing", Shown(ranked) + " " + Shown(ranked, 1), "1|2|3 cid|ann|bob");

        string Kept(GridModel m, int column, bool descending = false)
        {
            m.View.Sort(column, descending);
            return m.OrderAsSorted().Describe();
        }
        Check("sorted: no more than it takes", Kept(Sheet("Item,V", "pen,3", "axe,1", "pen,2"), 1), "V");
        Check("sorted: the rest where it is needed", Kept(Sheet("Item,V", "pen,3", "axe,1", "pen,2"), 0), "Item, then V");
        Check("sorted: no numbers for names that differ", Kept(Sheet("Date,Payee", "2025-01-01,x", "2025-01-01,b", "2025-01-03,m"), 1), "Payee");
        Check("sorted: descending", Kept(Sheet("Item,V", "pen,3", "axe,1", "fig,2"), 1, true), "V, last first");
        var numbered = Sheet("Item,V", "pen,3", "axe,1");
        numbered.DeclareRowOrder(numbered.OrderAsListed());
        Check("sorted: numbers that are there stay", Kept(numbered, 1), "Item, then the order entered (Row)");
    }

    /// <summary>What an order means to LAG, said with two rows of the table.</summary>
    private static void Examples()
    {
        const string Lag = "=LAG(Amount)";
        var m = Sheet("Date,Payee,Amount,Prev", $"2025-03-09,Phone,30,{Lag}", $"2025-03-03,Groceries,52,{Lag}", $"2025-03-05,Rent,900,{Lag}");
        var listed = m.OrderAsListed();
        string Told(TableOrder order, int row = 2, string function = "LAG") => m.ExampleOf(order, new[] { function }, row)?.Text ?? "nothing";

        Check("example: by date, with a name to know it by", Told(TableOrder.Of("Date")),
            "For 2025-03-05 Rent (row 3), the previous row is 2025-03-03 Groceries (row 2).");
        Check("example: the same row by another column", Told(TableOrder.Of("Payee")), "For Rent (row 3), the previous row is Phone (row 1).");
        Check("example: as listed", Told(listed), "For Rent (row 3), the previous row is Groceries (row 2).");
        Check("example: as listed, the last first", Told(listed with { LastFirst = true }, 1), "For Groceries (row 2), the previous row is Rent (row 3).");
        Check("example: the last first counts the same", Told(TableOrder.Of("Date") with { LastFirst = true }), Told(TableOrder.Of("Date")));
        Check("example: a row that the grid shows elsewhere", Told(TableOrder.Of("Date"), -1),
            "For 2025-03-09 Phone (row 1), the previous row is 2025-03-05 Rent (row 3).");
        Check("example: the first row has none", Told(TableOrder.Of("Date"), 1), Told(TableOrder.Of("Date"), -1));
        Check("example: LEAD", Told(TableOrder.Of("Date"), 2, "LEAD"), "For 2025-03-05 Rent (row 3), the next row is 2025-03-09 Phone (row 1).");
        Check("example: a running total", Told(TableOrder.Of("Payee"), 2, "RUNNING_SUM"), "Rent (row 3) comes right after Phone (row 1).");
        Check("example: in the bar's tip", OrderStatus.Of(m, false).Tip.EndsWith("the previous row is 2025-03-05 Rent (row 3). Is that right?"), true);
        m.SetCell(2, 0, "");
        Check("example: not a row still being filled in", Told(TableOrder.Of("Date")),
            "For 2025-03-09 Phone (row 1), the previous row is 2025-03-03 Groceries (row 2).");

        m = Sheet("Item,V", "pen,3", "axe,1");
        Check("example: no formula needs it", (m.ExampleOf(TableOrder.Of("Item")), OrderStatus.Of(m, false).Tip.Contains("previous")), ((OrderExample?)null, false));
        m = Sheet("Item,V,P", "pen,3,=LAG(V BY Item)", "axe,1,=LAG(V BY Item)");
        Check("example: not for a BY of its own", (m.FunctionsGoingByRows().Count, m.ExampleOf(TableOrder.Of("V"))), (1, (OrderExample?)null));

        // It says what LAG does, whatever the order.
        var random = new Random(7);
        int wrong = 0, told = 0;
        for (int t = 0; t < 80; t++)
        {
            var numbers = Enumerable.Range(1, 8).OrderBy(_ => random.Next()).ToArray();
            m = Sheet("Acc,N,V,L", numbers.Select(k => $"{"ab"[random.Next(2)]},{k},{k * 10},=LAG(V)").ToArray());
            var order = t % 4 == 3 ? m.OrderAsListed() : t % 4 == 2 ? TableOrder.Of("Acc", "N") : TableOrder.Of("N");
            m.DeclareRowOrder(order with { LastFirst = random.Next(2) == 0, Separate = random.Next(2) == 0 ? new[] { "Acc" } : Array.Empty<string>() });
            int lag = m.ResolveColumn("L");
            for (int r = 0; r < 8; r++)
            {
                var example = m.ExampleOf(m.RowOrder!, new[] { "LAG" }, r);
                var read = m.SourcesOf(r, lag);
                if (read.Count == 0 ? example?.Row == r : example?.Row != r || !example.Text.TrimEnd('.', ')').EndsWith($"row {read[0].Row + 1}")) wrong++;
                told += read.Count;
            }
        }
        Check("example: agrees with LAG", (wrong, told > 400), (0, true));
    }

    private static void Pasting()
    {
        var m = Sheet("Row,V", ",x", ",y");
        m.DeclareRowOrder(new TableOrder { By = new[] { "Row" }, Numbered = true });
        var result = m.PasteBlock(2, 1, new[] { new[] { "p" }, new[] { "q" } });
        Check("paste: numbers new rows", Shown(m) + " " + Shown(m, 1), "1|2|3|4 x|y|p|q");
        GridModel.Replay(result.Changes, undo: true);
        Check("paste: and takes the numbers back", Shown(m), "1|2||");

        m = new GridModel();
        foreach (string column in new[] { "Row", "V" }) m.AddColumn(column);
        m.AddRow("", "first");
        m.DeclareRowOrder(new TableOrder { By = new[] { "Row" }, Numbered = true });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        m.PasteBlock(1, 1, Enumerable.Range(0, 20_000).Select(i => new[] { "v" + i }).ToArray());
        Check("paste: 20,000 rows are numbered quickly", (m.GetCell(20_000, 0), watch.ElapsedMilliseconds < 3000), ("20001", true));
    }

    private static void Samples()
    {
        foreach (var (name, model) in SampleTables.Create())
        {
            bool takes = !FunctionLibrary.IsLibrary(name) && !Reports.IsReports(name);
            Check($"sample {name}: order declared", model.RowOrder != null, takes);
            if (!takes) continue;
            Check($"sample {name}: nothing left open", (model.CountOutOfPlace(model.RowOrder!), model.OrderProblems().Count), (0, 0));
        }
    }

    private static void RandomTables()
    {
        var random = new Random(20251226);
        string[] formulas =
        {
            "=RUNNING_SUM(V)", "=LAG(V)", "=LEAD(V, 2, 0)", "=LAG(out, 1, 1) + V", "=FIRST(V) - LAST(V)", "=MOVING_SUM(V, 3)",
            "=ROW_NUMBER()", "=RUNNING_MAX(V BY G)", "=LAG(out, 1, 0 BY G) + V", "=LAG(V ORDER BY V, Year, Month, G)"
        };
        int wrong = 0;
        for (int i = 0; i < 400; i++)
        {
            string formula = formulas[i % formulas.Length];
            var order = new TableOrder
            {
                By = new[] { "G", "Year", "Month" },
                Separate = random.Next(2) == 0 ? new[] { "G" } : Array.Empty<string>(),
                LastFirst = random.Next(2) == 0
            };
            var rows = (from g in "abc" from y in Enumerable.Range(1, 3) from month in new[] { "Jan", "Feb", "Mar" }
                        where random.Next(4) > 0 select $"{g},{y},{month},{random.Next(20)}").ToList();
            string Result(IEnumerable<string> stored, bool arrange)
            {
                var m = Sheet("G,Year,Month,V,out", stored.ToArray());
                for (int r = 0; r < m.RowCount; r++) m.SetCell(r, 4, formula);
                m.SetRowOrder(order);
                if (arrange) m.ArrangeRows();
                return string.Join(" ", Enumerable.Range(0, m.RowCount)
                    .Select(r => $"{m.GetCell(r, 0)}{m.GetCell(r, 1)}{m.GetCell(r, 2)}={m.GetCell(r, 4)}").OrderBy(s => s, StringComparer.Ordinal));
            }
            string expected = Result(rows, arrange: false);
            var mixed = rows.OrderBy(_ => random.Next()).ToList();
            if (Result(mixed, false) != expected || Result(mixed, true) != expected || expected.Contains('#')) wrong++;
        }
        Check("random tables: the same however they are stored", wrong, 0);
    }

    private static void Scale()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var m = Balance(Enumerable.Range(1, 50_000).Reverse().ToArray());
        m.DeclareRowOrder(TableOrder.Of("Period"));
        Check("scale: in order", m.GetCell(49_999, 0), "Year 50000");
        Check("scale: calculated", m.GetCell(2, 1), "640");
        int row = m.AddRow("Year 2.5", "1", "1", "");
        Check("scale: one row's place", m.PlaceOf(row) is 2 or 3, true);
        Check("scale: guessed", m.GuessRowOrder() != null && m.OrderProblems().Count == 0, true);
        Check("scale: 50,000 rows within 10 s", clock.ElapsedMilliseconds < 10_000, true);
        Console.WriteLine($"  (order, 50,000 rows: {clock.ElapsedMilliseconds} ms)");
    }
}