using System.Globalization;

namespace Columnwright;

/// <summary>Tests for pasting blocks, CSV import, making a table from a column, and summaries of linked rows.</summary>
internal static class RelationalTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Delimited();
        Paste();
        Import();
        Extract();
        Sample();
    }

    private static string Show(IEnumerable<string[]> rows) => string.Join("/", rows.Select(r => string.Join("|", r)));

    private static void Delimited()
    {
        Check("tsv: block", Show(DelimitedText.Parse("a\tb\r\nc\t\r\n", '\t')), "a|b/c|");
        Check("tsv: quoted line break", Show(DelimitedText.Parse("\"one\ntwo\"\tx", '\t')), "one\ntwo|x");
        Check("csv: quotes and commas", Show(DelimitedText.Parse("\"a, \"\"b\"\"\",c\n", ',')), "a, \"b\"|c");
        Check("csv: a stray quote is text", Show(DelimitedText.Parse("\"a\" b,c", ',')), "\"a\" b|c");
        Check("csv: unclosed quote is text", Show(DelimitedText.Parse("\"a,b\nc", ',')), "\"a|b/c");
        Check("csv: blank last cell", DelimitedText.Parse("a,", ',')[0].Length, 2);
        Check("csv: semicolons", DelimitedText.DetectDelimiter("a;b;c\n1,5;2;3"), ';');
        Check("csv: commas inside quotes don't count", DelimitedText.DetectDelimiter("\"a,b,c\";d"), ';');
    }

    private static List<TableEntry> Link(params (string Name, GridModel Model)[] models)
    {
        var tables = models.Select(m => new TableEntry(m.Name, m.Model)).ToList();
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(tables);
        return tables;
    }

    private static GridModel Model(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (string c in columns) model.AddColumn(c);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    private static void Paste()
    {
        var people = Model(new[] { "Name", "ID" }, new[] { "Ann", "a" }, new[] { "Bob", "b" });
        var orders = Model(new[] { "Order", "Customer", "Due", "ID" }, new[] { "1", "", "", "o1" });
        Link(("People", people), ("Orders", orders));
        orders.SetColumnFormat(1, ColumnFormat.Link("People"));
        orders.SetColumnFormat(2, ColumnFormat.Date());

        int notices = 0;
        orders.CellChanged += (_, _) => notices++;
        var result = orders.PasteBlock(0, 0, DelimitedText.Parse("7\tbob\t3/4/2026\n8\tZed\t\n9\tAnn\t=1+1\textra\tmore", '\t'),
            CultureInfo.GetCultureInfo("en-US"));
        Check("paste: rows added", result.RowsAdded, 2);
        Check("paste: told once", notices, 1);
        Check("paste: name becomes ID", orders.GetSource(0, 1), "b");
        Check("paste: unknown name kept", orders.GetSource(1, 1), "Zed");
        Check("paste: local date stored as ISO", orders.GetSource(0, 2), "2026-03-04");
        Check("paste: formula", orders.GetCell(2, 2), "2");
        Check("paste: ID column left alone", orders.GetSource(0, 3), "o1");
        Check("paste: ID cells reported", result.Skipped, 1);

        GridModel.Replay(result.Changes, undo: true);
        Check("paste undo: value", orders.GetSource(0, 0), "1");
        Check("paste undo: blank again", orders.GetSource(0, 1), "");
        GridModel.Replay(result.Changes, undo: false);
        Check("paste redo", orders.GetSource(2, 1), "a");
    }

    private static void Import()
    {
        var model = CsvImport.Build(DelimitedText.Parse("ID,Item,Item,,\n1,=SUM(A),x,,\n\n2,b,y,z,\n", ','));
        Check("import: headers", string.Join("|", model.Columns.Select(c => c.Header)), "Source ID|Item|Item 2|Column4");
        Check("import: blank lines dropped", model.RowCount, 2);
        Check("import: formulas stay text", model.GetCell(0, 1), "=SUM(A)");
        Check("import: table name", CsvImport.TableName("Library", new[] { "Sheet1" }), "Library data");
        Check("import: taken name", CsvImport.TableName("sheet1", new[] { "Sheet1" }), "sheet1 2");
        Check("import: utf-8", IncomingData.Decode(new byte[] { 0xC3, 0xA9 }), "\u00E9");
        Check("import: ansi", IncomingData.Decode(new byte[] { 0xE9 }), "\u00E9");
    }

    private static void Extract()
    {
        var orders = Model(new[] { "Order", "Customer", "Amount" },
            new[] { "1", "Acme", "10" }, new[] { "2", "ACME Ltd.", "5" }, new[] { "3", "Birch", "2" },
            new[] { "4", "acme", "" }, new[] { "5", "", "9" });
        var customers = Model(new[] { "Name" }, new[] { "birch" });
        Link(("Orders", orders), ("Customers", customers));

        var values = orders.DistinctValues(1);
        Check("extract: spellings", values.Count, 3);
        Check("extract: near-duplicates share a name", values[1].Suggested, "Acme");
        Check("extract: formula column refused", Model(new[] { "a" }, new[] { "=1" }).CheckExtractable(0) != null, true);

        GridModel.ExtractInto(orders, 1, customers, values.ToDictionary(v => v.Text, v => v.Suggested));
        Check("extract: existing row reused", customers.RowCount, 2);
        Check("extract: merged", orders.GetDisplay(1, 1), "Acme");
        Check("extract: cells hold IDs", orders.GetSource(0, 1), customers.GetCell(1, customers.IdColumn));
        Check("extract: blank stays blank", orders.GetSource(4, 1), "");
        int list = customers.ResolveColumn("Orders");
        Check("extract: other end listed", customers.GetDisplay(1, list), "1, 2, 4");
        Check("extract: totals offered", string.Join("|", customers.TotallableColumns(list)), "Order|Amount");

        int count = customers.AddLinkSummary(list, null);
        int total = customers.AddLinkSummary(list, "Amount");
        count = customers.ResolveColumn("Orders count"); // the total went in ahead of it
        Check("rollup: count", customers.GetCell(1, count), "3");
        Check("rollup: total", customers.GetCell(1, total), "15");
        orders.SetCell(3, 2, "1");
        Check("rollup: follows an edit", customers.GetCell(1, total), "16");
        orders.RenameColumn(2, "Value");
        Check("rollup: follows a rename", customers.Columns[total].Formula, "=SumByID(Orders).Value");
        orders.SetCell(0, 2, "n/a");
        Check("rollup: text is an error", customers.GetCell(1, total), "#VALUE!");
        Check("rollup: clone keeps it", customers.Clone().Columns[total].Formula, "=SumByID(Orders).Value");
    }

    private static void Sample()
    {
        var customers = SampleTables.Create().Single(t => t.Name == "Customers").Model;
        Check("sample: linked names", customers.GetDisplay(0, 2), "2001, 2003, 2005");
        Check("sample: count", customers.GetCell(0, 3), "3");
        Check("sample: total", customers.GetCell(0, 4), "529.5");
    }
}
