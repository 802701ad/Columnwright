using System.IO.Compression;
using System.Text;

namespace Columnwright;

/// <summary>Tests for reading dates and amounts of other programs, Excel workbooks, and exporting a table as CSV.</summary>
internal static class ImportTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Dates();
        Amounts();
        Guessing();
        Converting();
        Workbooks();
        BadWorkbooks();
        Pulling();
        Settings();
        Exporting();
    }

    private static string Fails(Action action)
    {
        try { action(); return "no error"; }
        catch (FormatException ex) { return ex.Message; }
    }

    private static void Says(string name, string message, params string[] parts) =>
        Check(name, parts.All(message.Contains) ? "ok" : message, "ok");

    // ── Reading values ──────────────────────────────────────────────────

    private static void Dates()
    {
        void Date(string text, Reading how, string? expected) =>
            Check($"date: {text} {how}", ColumnReading.Read(text, how), expected);

        Date("3/4/2026", Reading.MonthFirst, "2026-03-04");
        Date("3/4/2026", Reading.DayFirst, "2026-04-03");
        Date("3/4/2026", Reading.YearFirst, null);
        Date("13/4/2026", Reading.MonthFirst, null);
        Date("29/2/2026", Reading.DayFirst, null);
        Date("29.02.2024", Reading.DayFirst, "2024-02-29");
        Date("03-04-26", Reading.MonthFirst, "2026-03-04");
        Date("1/2/99", Reading.MonthFirst, "1999-01-02");
        Date("2026/3/4", Reading.YearFirst, "2026-03-04");
        Date("2026-03-04", Reading.DayFirst, "2026-03-04");
        Date("04-Mar-2026", Reading.MonthFirst, "2026-03-04");
        Date("4 March 2026", Reading.DayFirst, "2026-03-04");
        Date("Mar 4, 2026", Reading.DayFirst, "2026-03-04");
        Date("4 Marble 2026", Reading.DayFirst, null);
        Date("3/4/2026 2:05 PM", Reading.MonthFirst, "2026-03-04 14:05");
        Date("3/4/2026 12:00:00 AM", Reading.MonthFirst, "2026-03-04");
        Date("2026-03-04T10:11:12", Reading.YearFirst, "2026-03-04 10:11:12");
        Date("3/4/2026 25:00", Reading.MonthFirst, null);
        Date("3/4", Reading.MonthFirst, null);
        Date("3/4-2026", Reading.MonthFirst, null);
        Date("0/1/2026", Reading.MonthFirst, null);
        Date("0000-01-01", Reading.YearFirst, null);
    }

    private static void Amounts()
    {
        void Amount(string text, Reading how, string? expected) =>
            Check($"amount: {text} {how}", ColumnReading.Read(text, how), expected);

        Amount("$1,234.50", Reading.DecimalPoint, "1234.50");
        Amount("$1,234.50", Reading.DecimalComma, null);
        Amount("1.234,50 \u20AC", Reading.DecimalComma, "1234.50");
        Amount("1,234", Reading.DecimalPoint, "1234");
        Amount("1,234", Reading.DecimalComma, "1.234");
        Amount("1.234", Reading.DecimalPoint, "1.234");
        Amount("1.234", Reading.DecimalComma, "1234");
        Amount("(12.00)", Reading.DecimalPoint, "-12.00");
        Amount("($12.00)", Reading.DecimalPoint, "-12.00");
        Amount("-$5", Reading.DecimalPoint, "-5");
        Amount("$-5", Reading.DecimalPoint, "-5");
        Amount("\u22125,5", Reading.DecimalComma, "-5.5");
        Amount("12.50-", Reading.DecimalPoint, "-12.50");
        Amount("(-5)", Reading.DecimalPoint, null);
        Amount("(0.00)", Reading.DecimalPoint, "0.00");
        Amount(".5", Reading.DecimalPoint, "0.5");
        Amount("1\u00A0234\u00A0567,8", Reading.DecimalComma, "1234567.8");
        Amount("CHF 1'234.50", Reading.DecimalPoint, "1234.50");
        Amount("1,23", Reading.DecimalPoint, null);
        Amount("1,234 567", Reading.DecimalPoint, null);
        Amount("007", Reading.DecimalPoint, "007");
        Amount("1e5", Reading.DecimalPoint, "1e5");
        Amount("ABC 123", Reading.DecimalPoint, null);
        Amount("12%", Reading.DecimalPoint, null);
        Amount("$", Reading.DecimalPoint, null);
        Amount(".", Reading.DecimalPoint, null);
        Amount("-", Reading.DecimalPoint, null);
    }

    private static string Guess(params string[] columns)
    {
        // Each column as its values, separated by bars.
        var values = columns.Select(c => c.Split('|')).ToArray();
        var rows = Enumerable.Range(0, values.Max(v => v.Length)).Select(r => values.Select(v => r < v.Length ? v[r] : "").ToArray()).ToList();
        return string.Join("; ", ColumnReading.Guess(columns.Length, rows)
            .Select(g => $"{g.Column} {string.Join("/", g.Choices)}{(g.Suggested is { } s ? "" : " ?")}{(g.Choices.Count > 1 && g.Suggested != null ? " -> " + g.Suggested : "")}"));
    }

    private static void Guessing()
    {
        Check("guess: could be either", Guess("3/4/2026|5/6/2026"), "0 MonthFirst/DayFirst ?");
        Check("guess: a 13th settles it", Guess("3/4/2026|13/6/2026"), "0 DayFirst");
        Check("guess: the 13th of a month", Guess("3/4/2026|6/13/2026"), "0 MonthFirst");
        Check("guess: same either way", Guess("4/4/2026"), "0 DayFirst");
        Check("guess: stored that way already", Guess("2026-03-04|2026-03-05"), "");
        Check("guess: year first", Guess("2026/3/4"), "0 YearFirst");
        Check("guess: month names", Guess("4 Mar 2026|5 Mar 2026"), "0 DayFirst");
        Check("guess: a few others", Guess("13/4/2026|14/4/2026|15/4/2026|16/4/2026|n/a|n/a"), "0 DayFirst");
        Check("guess: too many others", Guess("13/4/2026|x|y"), "");
        Check("guess: missing values don't count", Guess("13/4/2026|n/a|-|TBD", "-|n/a"), "0 DayFirst");
        Check("guess: another column settles it", Guess("3/4/2026", "13/4/2026"), "0 MonthFirst/DayFirst -> DayFirst; 1 DayFirst");
        Check("guess: others that disagree don't", Guess("3/4/2026", "13/4/2026", "4/13/2026"),
            "0 MonthFirst/DayFirst ?; 1 DayFirst; 2 MonthFirst");
        Check("guess: plain numbers", Guess("1|2.5|-3|007"), "");
        Check("guess: thousands or decimals", Guess("1,234|5"), "0 DecimalPoint/DecimalComma ?");
        Check("guess: decimals settle it", Guess("1,234|5.5"), "0 DecimalPoint");
        Check("guess: comma", Guess("12,50|7"), "0 DecimalComma");
        Check("guess: 1.234 in a file with commas", Guess("12,50|7", "1.234|2.000"), "0 DecimalComma; 1 DecimalComma");
        Check("guess: 1.234 otherwise", Guess("1.234|2.000"), "");
        Check("guess: whole dollars", Guess("$5|$7"), "0 DecimalPoint");
        Check("guess: two currencies stay", Guess("$5|\u20AC7"), "");
        Check("guess: words", Guess("a|b", "", "Smith, A"), "");
        Check("guess: nothing", Guess(""), "");
    }

    private static Feed Rows(string csv) => CsvImport.Read(DelimitedText.Parse(csv, ';'));

    private static string Show(GridModel model) => string.Join("/", Enumerable.Range(0, model.RowCount)
        .Select(r => string.Join("|", Enumerable.Range(0, model.ColumnCount).Select(c => model.GetSource(r, c)))));

    private static void Converting()
    {
        var feed = Rows("Date;Amount;Note\n3/4/2026;$1,234.50;=1\nn/a;($5);3/4/2026");
        var made = feed.Converted(new[] { "Date: month first", "amount: 1,234.50" });
        var model = CsvImport.Build(made);
        Check("convert: cells", Show(model), "2026-03-04|1234.50|==1/n/a|-5|3/4/2026");
        Check("convert: shown as dates", model.Columns[0].Format, ColumnFormat.Date());
        Check("convert: shown as money", model.Columns[1].Format, ColumnFormat.Currency("$"));
        Check("convert: others as they are", model.Columns[2].Format, null);
        Says("convert: what stayed is noted", string.Join("|", made.Notes), "Date: 1 left as text", "n/a");
        Check("convert: original untouched", feed.Rows[0][0], "3/4/2026");

        Says("convert: no such column", Fails(() => feed.Converted(new[] { "Day: month first" })), "'Day'", "Date, Amount, Note");
        Says("convert: several currencies", Fails(() => Rows("A\n$5\n\u20AC7").Converted(new[] { "A: 1,234.50" })), "several currencies");
        Check("convert: whole amounts", CsvImport.Build(Rows("A\n$5").Converted(new[] { "A: 1,234.50" })).Columns[0].Format, ColumnFormat.Currency("$", 0));
        Check("convert: no currency", CsvImport.Build(Rows("A\n1,234.5").Converted(new[] { "A: 1,234.50" })).Columns[0].Format, null);
        Check("convert: entry", ColumnReading.Parse("a: b: Day First"), ((string, Reading)?)("a: b", Reading.DayFirst));
        Check("convert: not an entry", ColumnReading.Parse("Date"), null);
    }

    // ── Workbooks ───────────────────────────────────────────────────────

    /// <summary>An .xlsx file with these sheets, each given as the inside of its sheetData.</summary>
    private static byte[] Workbook(string settings, params (string Name, string State, string Rows)[] sheets)
    {
        const string main = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
        const string relation = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + xml);
            }
            string Relations(IEnumerable<(string Id, string Type, string Target)> all) =>
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                string.Concat(all.Select(r => $"<Relationship Id=\"{r.Id}\" Type=\"{relation}/{r.Type}\" Target=\"{r.Target}\"/>")) + "</Relationships>";

            Part("_rels/.rels", Relations(new[] { ("rId1", "officeDocument", "xl/workbook.xml") }));
            Part("xl/workbook.xml", $"<workbook {main} xmlns:r=\"{relation}\"><workbookPr {settings}/><sheets>" + string.Concat(sheets.Select((s, i) =>
                $"<sheet name=\"{s.Name}\" sheetId=\"{i + 1}\"{(s.State.Length > 0 ? $" state=\"{s.State}\"" : "")} r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            // One target from the folder of the workbook, one from the root, as different programs write them.
            Part("xl/_rels/workbook.xml.rels", Relations(sheets.Select((_, i) =>
                    ($"rId{i + 1}", "worksheet", (i % 2 == 0 ? "" : "/xl/") + $"worksheets/sheet{i + 1}.xml"))
                .Append(("rId98", "styles", "styles.xml")).Append(("rId99", "sharedStrings", "sharedStrings.xml"))));
            // Styles: 0 plain, 1 date, 2 time, 3 elapsed, 4 a date format of its own, 5 a colour and text with a d in it, 6 dollars.
            Part("xl/styles.xml", $"<styleSheet {main}><numFmts><numFmt numFmtId=\"164\" formatCode=\"[$-409]d\\-mmm\\-yy;@\"/>" +
                "<numFmt numFmtId=\"165\" formatCode=\"[Red]0.0&quot; days&quot;\"/><numFmt numFmtId=\"166\" formatCode=\"&quot;$&quot;#,##0.00_);(&quot;$&quot;#,##0.00)\"/></numFmts>" +
                "<cellStyleXfs><xf numFmtId=\"14\"/></cellStyleXfs><cellXfs>" +
                string.Concat(new[] { 0, 14, 20, 46, 164, 165, 166 }.Select(n => $"<xf numFmtId=\"{n}\"/>")) + "</cellXfs></styleSheet>");
            Part("xl/sharedStrings.xml", $"<sst {main}><si><t>Name</t></si><si><r><t>Bo</t></r><r><rPr/><t xml:space=\"preserve\">b </t></r><rPh><t>x</t></rPh></si>" +
                "<si><t>two_x000D_\nlines, \"q\"</t></si></sst>");
            for (int i = 0; i < sheets.Length; i++)
                Part($"xl/worksheets/sheet{i + 1}.xml", $"<worksheet {main}><sheetData>{sheets[i].Rows}</sheetData></worksheet>");
        }
        return bytes.ToArray();
    }

    private static string Row(params string[] cells) => "<row>" + string.Concat(cells) + "</row>";
    private static string Cell(string value, int style = 0, string type = "", string place = "") =>
        $"<c{(place.Length > 0 ? $" r=\"{place}\"" : "")}{(style > 0 ? $" s=\"{style}\"" : "")}{(type.Length > 0 ? $" t=\"{type}\"" : "")}><v>{value}</v></c>";
    private static string Text(string text) => $"<c t=\"inlineStr\"><is><t>{text}</t></is></c>";

    private static string Show(IEnumerable<string[]> rows) => string.Join("/", rows.Select(r => string.Join("|", r)));

    private static void Workbooks()
    {
        string One(string cell, string settings = "")
        {
            var rows = new XlsxReader(Workbook(settings, ("S", "", Row(Text("A"), Text("B")) + Row(Text("x"), cell)))).Read();
            return rows[1].Length > 1 ? rows[1][1] : "";
        }
        Check("xlsx: shared text", One(Cell("1", type: "s")), "Bob ");
        Check("xlsx: escaped line break", One(Cell("2", type: "s")), "two\nlines, \"q\"");
        Check("xlsx: number", One(Cell("1234.5")), "1234.5");
        Check("xlsx: 15 digits", One(Cell("0.30000000000000004")), "0.3");
        Check("xlsx: no exponent", One(Cell("1E-3")), "0.001");
        Check("xlsx: long number", One(Cell("1.2345678901234E+16")), "12345678901234000");
        Check("xlsx: date", One(Cell("46085", 1)), "2026-03-04");
        Check("xlsx: date and time", One(Cell("46085.604166666664", 1)), "2026-03-04 14:30");
        Check("xlsx: custom date", One(Cell("46085", 4)), "2026-03-04");
        Check("xlsx: first day", One(Cell("1", 1)), "1900-01-01");
        Check("xlsx: after the day that never was", One(Cell("61", 1)), "1900-03-01");
        Check("xlsx: 1904 dates", One(Cell("44623", 1), "date1904=\"1\""), "2026-03-04");
        Check("xlsx: time", One(Cell("0.5", 2)), "12:00");
        Check("xlsx: elapsed", One(Cell("1.5625", 3)), "37:30");
        Check("xlsx: a d in quotes is no date", One(Cell("5", 5)), "5");
        Check("xlsx: money is a number", One(Cell("5", 6)), "5");
        Check("xlsx: true", One(Cell("1", type: "b")), "TRUE");
        Check("xlsx: error", One(Cell("#N/A", type: "e")), "#N/A");
        Check("xlsx: formula gives its result", One("<c t=\"str\"><f>A1&amp;1</f><v>x1</v></c>"), "x1");
        Check("xlsx: formula with an empty result", One("<c t=\"str\"><f>A1</f><v></v></c>"), "");
        Check("xlsx: ISO date cell", One(Cell("2026-03-04T00:00:00", type: "d")), "2026-03-04");

        // A title, a blank line and column, cells far apart, and a stray format at the end.
        string messy = Row(Cell("0", type: "s", place: "B1")) + "<row/>" +
                       Row(Cell("0", type: "s", place: "C3"), Cell("7", place: "XFD3")) + Row(Cell("8", place: "C4"), "<c r=\"D4\" s=\"1\"/>") +
                       Row(Cell("9", place: "XFD5"));
        Check("xlsx: title, gaps and blanks", Show(new XlsxReader(Workbook("", ("S", "", messy))).Read()), "Name|7/8|/|9");
        Check("xlsx: one column is no title", Show(new XlsxReader(Workbook("", ("S", "", Row(Text("A")) + Row(Text("b"))))).Read()), "A/b");
        Check("xlsx: nothing", new XlsxReader(Workbook("", ("S", "", ""))).Read().Count, 0);

        var several = new XlsxReader(Workbook("", ("Secret", "hidden", Row(Text("h"))), ("One", "", Row(Text("1"))), ("Two", "", Row(Text("2")))));
        Check("xlsx: sheets shown", string.Join("|", several.Sheets), "One|Two");
        Check("xlsx: first shown sheet", Show(several.Read()), "1");
        Check("xlsx: by name", Show(several.Read("two")), "2");
        Says("xlsx: no such sheet", Fails(() => several.Read("Three")), "'Three'", "One, Two");

        var typed = CsvImport.Build(CsvImport.Read(new XlsxReader(Workbook("", ("S", "",
            Row(Text("When"), Text("N")) + Row(Cell("46085", 1), Cell("1")) + Row("<c/>", Cell("2"))))).Read()), typedDates: true);
        Check("xlsx: date columns are shown as dates", (typed.Columns[0].Format, typed.Columns[1].Format), ((ColumnFormat?)ColumnFormat.Date(), (ColumnFormat?)null));
    }

    private static void BadWorkbooks()
    {
        Says("xlsx: not calculated", Fails(() => new XlsxReader(Workbook("", ("S", "", Row(Text("A")) + Row("<c r=\"A2\"><f>1+1</f></c>")))).Read()),
            "formulas without results", "A2", "Open it in Excel");
        Says("xlsx: old format", Fails(() => new XlsxReader(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 1, 2 })), ".xls workbook", "password");
        Says("xlsx: a web page", Fails(() => new XlsxReader("<!DOCTYPE html><p>Sign in"u8.ToArray())), "not an Excel workbook", "web page");
        Says("xlsx: cut short", Fails(() => new XlsxReader(Workbook("", ("S", "", Row(Text("A"))))[..400])), "can't be read");
        var other = new MemoryStream();
        using (var zip = new ZipArchive(other, ZipArchiveMode.Create, leaveOpen: true)) zip.CreateEntry("a.txt");
        Says("xlsx: another ZIP file", Fails(() => new XlsxReader(other.ToArray())), "not an Excel workbook");
        Says("csv: a workbook", Fails(() => FeedReader.Read(IncomingData.Decode(Workbook("", ("S", "", ""))), new ExternalSource { Format = "csv" })),
            "not CSV", "set the format to xlsx");
        string bomb = "<!DOCTYPE x [<!ENTITY a \"aaaa\">]>";
        Says("xlsx: no entities", Fails(() =>
        {
            var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var writer = new StreamWriter(zip.CreateEntry("_rels/.rels").Open());
                writer.Write(bomb + "<Relationships>&a;</Relationships>");
            }
            _ = new XlsxReader(bytes.ToArray());
        }), "can't be read");
    }

    // ── Pulls ───────────────────────────────────────────────────────────

    private static GridModel Table(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (string c in columns) model.AddColumn(c);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    private static List<TableEntry> Doc(GridModel model) => new() { new TableEntry("T", model) };

    private static void Pulling()
    {
        string folder = Directory.CreateTempSubdirectory("columnwright-xlsx").FullName;
        try
        {
            string path = Path.Combine(folder, "bank.xlsx");
            File.WriteAllBytes(path, Workbook("", ("Info", "", Row(Text("x"))), ("Data", "",
                Row(Text("Date; when"), Text("id"), Text("Amount")) + Row(Cell("46085", 1), Cell("1"), Text("1.234,50 \u20AC")) +
                Row(Cell("46086", 1), Cell("2"), Text("=2, \"b\"\nc")))));
            var model = Table(new[] { "Column1" });
            model.External = new ExternalSource
            {
                Source = "bank.xlsx", Format = "xlsx", Sheet = "data", Mode = "purge", Convert = new[] { "Amount: 1.234,50" }
            };

            // As it is while the workbook is open in Excel.
            using var open = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            var result = ExternalPull.RunAsync(Doc(model), new[] { "T" }, folder).GetAwaiter().GetResult()[0];
            Check("pull xlsx: ok", result.Error, null);
            string shown = Show(result.Model!);
            Check("pull xlsx: cells", shown[..shown.LastIndexOf('|')].Replace(result.Model!.GetSource(0, 3), "ID"),
                "2026-03-04|1|1234.50|ID/2026-03-05|2|==2, \"b\"\nc");
            Check("pull xlsx: money format", result.Model!.Columns[2].Format, ColumnFormat.Currency("\u20AC"));
            Says("pull xlsx: what stayed text is said", result.Describe(), "2 added", "1 left as text");

            model.External = model.External with { Sheet = "Nope" };
            result = ExternalPull.RunAsync(Doc(model), new[] { "T" }, folder).GetAwaiter().GetResult()[0];
            Says("pull xlsx: no such sheet", result.Error ?? "", "Nope", "Info, Data");
            Says("pull xlsx: also in the exchange", result.Exchange!.Describe(false), "Nope");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        // Rows from before the conversion are found again by their dates.
        var old = Table(new[] { "Date", "V", "Note" }, new[] { "3/4/2026", "1", "mine" }, new[] { "2026-03-05", "2", "too" });
        old.External = new ExternalSource { Source = "x", Format = "csv", Key = new[] { "Date" }, Convert = new[] { "Date: month first" } };
        var pulled = ExternalPull.Apply(Doc(old), "T", "Date,V\n3/4/2026,10\n3/5/2026,20\n3/6/2026,30");
        Check("pull: keys are converted", (pulled.Added, pulled.Changed), (1, 2));
        Check("pull: rows", string.Join("/", Enumerable.Range(0, 3).Select(r => pulled.Model!.GetSource(r, 0) + "|" + pulled.Model.GetSource(r, 2))),
            "2026-03-04|mine/2026-03-05|too/2026-03-06|");
        Check("pull: the table's own format stays", pulled.Model!.Columns[0].Format, null);
        old.External = old.External with { Convert = new[] { "Day: month first" } };
        Says("pull: converting a column that isn't there", ExternalPull.Apply(Doc(old), "T", "Date,V\n1,2").Error ?? "", "'Day'");
    }

    private static void Settings()
    {
        var source = new ExternalSource
        {
            Source = "a.xlsx", Format = "xlsx", Sheet = "My sheet", Mode = "purge", Convert = new[] { "Date: day first", "Amount: 1.234,50" }
        };
        var model = Table(new[] { "A" });
        model.External = source;
        Check("settings: text view", GridTomlSerializer.Deserialize(GridTomlSerializer.Serialize(model)).External?.ToToml(), source.ToToml());
        Check("settings: fine", source.Check(), null);
        Says("settings: unknown reading", (source with { Convert = new[] { "Date: backwards" } }).Check() ?? "", "backwards", "day first");
        Says("settings: twice", (source with { Convert = new[] { "a: day first", "A: month first" } }).Check() ?? "", "more than once");
        Says("settings: a sheet of a CSV file", (source with { Format = "csv" }).Check() ?? "", "xlsx");
        Check("settings: another sheet has other fields", (source with { Sheet = "x" }).KeepingFields(source with { Fields = new[] { "A" } }).Fields.Count, 0);

        var edit = AiEdits.Run(Doc(Table(new[] { "A", "ID" }, new[] { "1", "i" })), "```toml\n[[edit]]\nop = \"set_external\"\ntable = \"T\"\n" +
            "source = \"b.xlsx\"\nformat = \"xlsx\"\nsheet = \"S\"\nmode = \"purge\"\nconvert = [\"Date: day first\"]\n# end of edits\n```");
        var set = edit.Tables?[0].Model.External;
        Check("settings: from AI", (set?.Sheet, set?.Convert.FirstOrDefault()), ("S", "Date: day first"));
        Says("settings: AI's are listed", string.Join("\n", edit.Changes), "external sheet = 'S'", "external convert = 'Date: day first'");
    }

    // ── Export ──────────────────────────────────────────────────────────

    private static void Exporting()
    {
        var people = Table(new[] { "Name", "ID" }, new[] { "Ann, \"A\"", "a" });
        var orders = Table(new[] { "Item", "Qty", "Double", "Who", "When" },
            new[] { "two\nlines", "2", "=Qty * 2", "a", "2026-03-04" }, new[] { "", "", "", "", "" },
            new[] { " x", "1", "=1/0", "", "" }, new[] { "==1", "", "", "", "" }, new[] { "", "", "", "", "" });
        var tables = new List<TableEntry> { new("People", people), new("Orders", orders) };
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(tables);
        orders.SetColumnFormat(3, ColumnFormat.Link("People"));
        orders.SetColumnFormat(4, ColumnFormat.Date());

        var (csv, rows, errors) = CsvExport.Build(orders);
        Check("export: text", csv, "Item,Qty,Double,Who,When\r\n\"two\nlines\",2,4,\"Ann, \"\"A\"\"\",2026-03-04\r\n\" x\",1,#DIV/0!,,\r\n=1,,,,\r\n");
        Check("export: counts", (rows, errors), (3, 1));

        var back = CsvImport.Build(DelimitedText.Parse(csv, ','));
        Check("export: reads back", (back.GetCell(0, 0), back.GetCell(0, 3), back.GetCell(1, 0), back.GetCell(2, 0)),
            ("two\nlines", "Ann, \"A\"", " x", "=1"));
    }
}
