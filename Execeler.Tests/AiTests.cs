namespace Exceler;

/// <summary>Tests for the whole-workbook export and for applying an AI assistant's edits.</summary>
internal static class AiTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Export();
        CrossTableEdits();
        Rejections();
        ColumnsTablesAndDefinitions();
        Problems();
        ReplyShapes();
        Samples();
        ColumnRules();
        ExternalSources();
        Topics();
    }

    private static void Topics()
    {
        var tables = Workbook();
        tables[0].Model.External = new ExternalSource { Source = "feed.json", Key = new[] { "Name" } };

        Check("topics: all is the whole guide", AiGuide.Build(AiTopics.All), AiGuide.Text);
        Check("topics: nothing left out when all", AiGuide.Text.Contains("Left out") || AiGuide.Text.Contains("{sql}") || AiGuide.Text.Contains("{linktype}"), false);

        // The example's tables aren't in this workbook, so only reading it is checked.
        Check("guide: heredoc example", AiGuide.Text.Contains("<<EOT\r\nSay \"hi\" to C:\\temp\r\nEOT\r\n"), true);
        Check("guide: example can be read",
            AiEdits.Run(tables, AiGuide.Text).Errors.Any(e => e.StartsWith("The edits could not be read", StringComparison.Ordinal)), false);

        string none = WorkbookExport.Build(tables, topics: AiTopics.None);
        Check("topics: sections gone", new[] { "LINKS\r\n", "REPORTS\r\n", "EXTERNAL TABLES", "set_external:", "COLUMN_SUM(", "SELECT ... WHERE", "see LINKS" }
            .Count(none.Contains), 0);
        Check("topics: omissions named", none.Contains("Left out of this reference") && none.Contains("external tables ("), true);
        Check("topics: settings not sent", none.Contains("feed.json"), false);
        Check("topics: data still sent", none.Contains("Widget"), true);

        string one = WorkbookExport.Build(tables, topics: AiTopics.External);
        Check("topics: chosen one kept", one.Contains("EXTERNAL TABLES") && one.Contains("set_external:") && one.Contains("feed.json"), true);
    }

    private static void ExternalSources()
    {
        var created = Apply(Workbook(), """
            [[edit]]
            op = "add_table"
            table = "Cpi"
            columns = ["Date", "CPI"]

            [[edit]]
            op = "set_external"
            table = "Cpi"
            source = "https://example.org/data?key=YOUR_KEY"
            transform = "SELECT json_extract(value,'$.date') AS Date, json_extract(value,'$.v') AS CPI FROM json_each(@body)"
            key = ["Date"]
            """);
        Check("set_external: accepted", string.Join(" ", created.Errors), "");
        var made = Table(created, "Cpi").External!;
        Check("set_external: defaults", $"{made.Format} {made.Mode}", "json upsert");
        Check("set_external: query kept", made.Transform.StartsWith("SELECT"), true);
        Check("set_external: source listed in full", created.Changes.Contains("Cpi: external source = 'https://example.org/data?key=YOUR_KEY'"), true);

        const string Secret = "https://me:pw@example.org/v2/0123456789abcdef0123/series?id=CPI&api_key=s3cret";
        var tables = Workbook();
        tables[0].Model.External = new ExternalSource { Source = Secret, Key = new[] { "Name" }, Fields = new[] { "Name" } };
        string text = WorkbookExport.Build(tables);
        Check("export: external settings", text.Contains("[external]"), true);
        Check("export: keys hidden", text.Contains("https://HIDDEN@example.org/v2/HIDDEN/series?id=HIDDEN&api_key=HIDDEN"), true);
        Check("export: no secret", text.Contains("s3cret") || text.Contains("0123456789abcdef") || text.Contains("me:pw"), false);
        Check("redact: formula",
            new ExternalSource { Source = "=\"https://x.org/a?key=\" || \"ab12\" || \"&s=\" || URLENCODE(Symbol())" }.RedactedSource(),
            "=\"https://x.org/a?key=\" || \"HIDDEN\" || \"&s=\" || URLENCODE(Symbol())");
        Check("redact: file path", new ExternalSource { Source = "feeds/0123456789abcdef0123.json" }.RedactedSource(),
            "feeds/0123456789abcdef0123.json");

        string Set(string settings) => "[[edit]]\nop = \"set_external\"\ntable = \"Products\"\n" + settings;

        var kept = Apply(tables, Set("mode = \"add\""));
        var after = Table(kept, "Products").External!;
        Check("set_external: left out stays", after.Source, Secret);
        Check("set_external: fields stay", string.Join(",", after.Fields), "Name");
        Check("set_external: only what changed is listed", string.Join("|", kept.Changes), "Products: external mode = 'add'");
        Check("set_external: original untouched", tables[0].Model.External!.Mode, "upsert");

        var echoed = Apply(tables, Set($"source = '{tables[0].Model.External!.RedactedSource()}'"));
        Check("set_external: echoed source keeps the key", Table(echoed, "Products").External!.Source, Secret);
        Check("set_external: hidden refused", Apply(tables, Set("source = \"https://other.org/?k=HIDDEN\"")).Errors.Count, 1);
        Check("set_external: upsert needs key", Apply(tables, Set("key = []")).Errors.Count, 1);
        Check("set_external: retired setting refused", Apply(tables, Set("where = \"1\"")).Errors.Count, 1);
        Check("set_external: unknown setting refused", Apply(tables, Set("url = \"x\"")).Errors.Count, 1);

        var removed = Apply(tables, "[[edit]]\nop = \"delete_external\"\ntable = \"Products\"");
        Check("delete_external", Table(removed, "Products").External == null, true);
    }

    private static void ColumnRules()
    {
        var result = Apply(Workbook(), """
            [[edit]]
            op = "set_column"
            table = "Orders"
            column = "Total"
            formula = "LookupByID(Product).Price * Qty"

            [[edit]]
            op = "add"
            table = "Orders"
            cells = { Product = "p2", Qty = "2" }
            """);
        Check("set_column: accepted", string.Join(" ", result.Errors), "");
        var orders = Table(result, "Orders");
        Check("set_column: matching cell follows", orders.GetSource(0, 2), "");
        Check("set_column: new row follows", orders.GetCell(1, 2), "40");
    }

    private static List<TableEntry> Workbook()
    {
        var products = new GridModel();
        foreach (string c in new[] { "Name", "Price", "ID" }) products.AddColumn(c);
        products.AddRow("Widget", "10", "p1");
        products.AddRow("Gadget", "20", "p2");

        var orders = new GridModel();
        foreach (string c in new[] { "Product", "Qty", "Total", "ID" }) orders.AddColumn(c);
        orders.AddRow("p1", "3", "=LookupByID(Product).Price * Qty", "o1");
        orders.AddRow("", "", "", "blank1");
        orders.AddRow("", "", "", "blank2");

        var tables = new List<TableEntry> { new("Products", products), new("Orders", orders) };
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList());
        return tables;
    }

    private static AiEditResult Apply(List<TableEntry> tables, string reply) => AiEdits.Run(tables, reply + "\n# end of edits\n");

    private static GridModel Table(AiEditResult result, string name) => result.Tables!.First(t => t.Name == name).Model;

    private static void Export()
    {
        var tables = Workbook();
        tables[0].Model.SetCell(1, 1, "=1/0");
        string text = WorkbookExport.Build(tables);
        Check("guide: leads the export", text.StartsWith(AiGuide.Title, StringComparison.Ordinal), true);
        Check("guide: every function", string.Join(" ", FunctionCatalog.All.Where(f => !AiGuide.Text.Contains(f.Name + "(")).Select(f => f.Name)), "");
        Check("export: request at the end", WorkbookExport.Build(tables, request: "Add VAT").TrimEnd().EndsWith("My request:\r\nAdd VAT", StringComparison.Ordinal), true);
        Check("export: every table", text.Contains("#=== table: Products ===") && text.Contains("#=== table: Orders ==="), true);
        Check("export: formula as typed", text.Contains("\"=LookupByID(Product).Price * Qty\""), true);
        Check("export: error as a comment", text.Contains("# error in Price: #DIV/0!"), true);
        Check("export: unused rows left out", text.Contains("blank1"), false);
        Check("export: sample says so", WorkbookExport.Build(tables, 1).Contains("PARTIAL: only the first 1 of 2 rows"), true);
    }

    private static void CrossTableEdits()
    {
        var tables = Workbook();
        var result = Apply(tables, """
            [[edit]]
            op = "add"
            table = "Orders"
            [edit.cells]
            Product = "new:doodad"
            Qty = "2"
            Total = "=LookupByID(Product).Price * Qty"

            [[edit]]
            op = "add"
            table = "Products"
            id = "new:doodad"
            cells = { Name = "Doodad", Price = 7 }

            [[edit]]
            op = "set"
            table = "Orders"
            id = "o1"
            [edit.cells]
            Qty = "4"
            """);
        Check("edits: no errors", string.Join("; ", result.Errors), "");
        Check("edits: no new problems", string.Join("; ", result.Problems), "");
        var orders = Table(result, "Orders");
        Check("edits: set, then the lookup follows", orders.GetCell(0, 2), "40");
        Check("edits: a new row fills the first unused one", orders.GetSource(1, 1), "2");
        Check("edits: row count unchanged", orders.RowCount, 3);
        Check("edits: placeholder links the two new rows", orders.GetCell(1, 2), "14");
        Check("edits: placeholder became a GUID", Guid.TryParse(orders.GetSource(1, 0), out _), true);
        Check("edits: new product has an ID", Table(result, "Products").GetSource(2, 2), orders.GetSource(1, 0));
        Check("edits: the original is untouched", tables[1].Model.GetSource(0, 1), "3");
        Check("edits: original row count", tables[0].Model.RowCount, 2);
    }

    private static void Rejections()
    {
        var tables = Workbook();
        string Error(string edit) => string.Join("; ", Apply(tables, "[[edit]]\n" + edit).Errors);
        bool Says(string edit, string part) => Error(edit).Contains(part);

        Check("reject: unknown row", Says("op = \"delete\"\ntable = \"Orders\"\nid = \"zz\"", "no row with the ID"), true);
        Check("reject: unknown column", Says("op = \"set\"\ntable = \"Orders\"\nid = \"o1\"\ncells = { Nope = \"1\" }", "no column"), true);
        Check("reject: ID column", Says("op = \"set\"\ntable = \"Orders\"\nid = \"o1\"\ncells = { ID = \"1\" }", "ID column"), true);
        Check("reject: unknown table", Says("op = \"delete\"\ntable = \"Nope\"\nid = \"o1\"", "no table"), true);
        Check("reject: unknown operation", Says("op = \"sort\"\ntable = \"Orders\"", "Unknown operation"), true);
        Check("reject: misspelled key", Says("op = \"delete\"\ntable = \"Orders\"\nid = \"o1\"\nrow = \"1\"", "'row' is not part"), true);
        Check("reject: made-up ID", Says("op = \"add\"\ntable = \"Orders\"\nid = \"abc\"\ncells = { Qty = \"1\" }", "new:name"), true);

        var mixed = Apply(tables, "[[edit]]\nop = \"delete\"\ntable = \"Orders\"\nid = \"o1\"\n[[edit]]\nop = \"delete\"\ntable = \"Orders\"\nid = \"zz\"");
        Check("reject: one bad edit rejects all", mixed.Tables == null, true);
        Check("reject: unreadable", AiEdits.Run(tables, "[[edit]]\nop = \"set").Errors.Count, 1);
        Check("reject: no edits", AiEdits.Run(tables, "I can't help with that.").Errors.Count, 1);
    }

    private static void ColumnsTablesAndDefinitions()
    {
        var tables = Workbook();
        var result = Apply(tables, """
            [[edit]]
            op = "rename_column"
            table = "Products"
            column = "Price"
            to = "Unit price"

            [[edit]]
            op = "add_column"
            table = "Orders"
            column = "Doubled"
            fill = "=Twice(Total)"

            [[edit]]
            op = "set_function"
            table = "Orders"
            name = "Twice"
            definition = "x => x * 2"

            [[edit]]
            op = "set_value"
            table = "Orders"
            name = "Sum"
            formula = "COLUMN_SUM(Total)"

            [[edit]]
            op = "set_validation"
            table = "Orders"
            name = "Positive"
            formula = <<EOT
            Qty > 0
            EOT

            [[edit]]
            op = "add_table"
            table = "Notes"
            columns = ["Text"]

            [[edit]]
            op = "add"
            table = "Notes"
            cells = { Text = "hello" }
            """);
        Check("schema: no errors", string.Join("; ", result.Errors), "");
        var orders = Table(result, "Orders");
        Check("schema: lookup in another table follows a rename", orders.GetSource(0, 2), "=LookupByID(Product).[Unit price] * Qty");
        Check("schema: ID stays last", orders.Columns[^1].Header, "ID");
        Check("schema: fill and function", orders.GetCell(0, 3), "60");
        Check("schema: value", orders.GetValueResults()[0].Display, "30");
        Check("schema: validation", orders.ValidationDefinitions.Count, 1);
        Check("schema: new table", Table(result, "Notes").GetSource(0, 0), "hello");
        Check("schema: originals keep their columns", tables[1].Model.ColumnCount, 4);

        var removed = Apply(tables, "[[edit]]\nop = \"delete_table\"\ntable = \"Products\"");
        Check("schema: delete table", removed.Tables!.Count, 1);
        Check("schema: removal is flagged", removed.RemovedTables, true);
        Check("schema: broken lookup is reported", removed.Problems.Any(p => p.Contains("#N/A")), true);

        var bad = Apply(tables, "[[edit]]\nop = \"set_function\"\ntable = \"Orders\"\nname = \"Bad\"\ndefinition = \"x => y\"");
        Check("schema: a broken function is rejected", bad.Tables == null, true);
    }

    private static void Problems()
    {
        var tables = Workbook();
        tables[0].Model.SetCell(0, 0, "=1/0"); // already broken: not reported again
        var result = Apply(tables, """
            [[edit]]
            op = "set"
            table = "Orders"
            id = "o1"
            [edit.cells]
            Qty = "=SQL(\"SELECT nope FROM Products\")"
            """);
        Check("problems: failed query is reported", result.Problems.Any(p => p.Contains("#SQL!")), true);
        Check("problems: old ones are not", result.Problems.Any(p => p.StartsWith("Products", StringComparison.Ordinal)), false);
    }

    private static void ReplyShapes()
    {
        var tables = Workbook();
        const string Edit = "[[edit]]\nop = \"delete\"\ntable = \"Orders\"\nid = \"o1\"\n";

        var fenced = AiEdits.Run(tables, "Here you go:\n\n```toml\n" + Edit + "# end of edits\n```\n\nThis deletes the order.");
        Check("reply: prose and fences", fenced.Tables != null && fenced.Warnings.Count == 0, true);
        var bare = AiEdits.Run(tables, "Sure.\n" + Edit);
        Check("reply: leading prose", bare.Tables != null, true);
        Check("reply: missing end marker warns", bare.Warnings.Count, 1);
    }

    private static void Samples()
    {
        var tables = SampleTables.Create().ToList();
        foreach (var table in tables) RowIds.Ensure(table.Model);
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(tables);

        string text = WorkbookExport.Build(tables);
        Check("samples: all tables exported", tables.All(t => text.Contains($"#=== table: {t.Name} ===")), true);

        var target = tables.First(t => t.Name == "Invoice").Model;
        string id = target.GetSource(0, target.IdColumn);
        var result = Apply(tables, $"[[edit]]\nop = \"delete\"\ntable = \"Invoice\"\nid = \"{id}\"");
        Check("samples: delete applies", string.Join("; ", result.Errors), "");
        Check("samples: one row fewer", Table(result, "Invoice").RowCount, target.RowCount - 1);
    }
}
