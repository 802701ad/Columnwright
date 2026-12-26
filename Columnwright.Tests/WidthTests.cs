using System.Data.SQLite;

namespace Columnwright;

/// <summary>Tests for column widths and row heights: fitted by themselves, chosen, kept through changes and in files.</summary>
internal static class WidthTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Fitted();
        Chosen();
        ThroughChanges();
        InText();
        string dir = Path.Combine(Path.GetTempPath(), "columnwright-widths-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            InFiles(dir, "clrs");
            InFiles(dir, "clrz");
            BesideAnotherMetaTable(dir);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static GridModel Sheet(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (string column in columns) model.AddColumn(column);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    private static string Widths(GridModel model) => string.Join(",", Enumerable.Range(0, model.ColumnCount).Select(model.GetColumnWidth));
    private static string ChosenOf(GridModel model) => string.Join(",", model.Columns.Select(c => c.Width?.ToString() ?? "-"));

    private static void Fitted()
    {
        var model = Sheet(new[] { "Qty", "A longer header", "Text", "Long" },
            new[] { "1", "x", "twelve chars", new string('x', 300) }, new[] { "2", "y", "two\nlines", "" });
        Check("width: fitted to header and cells, within bounds", Widths(model), "8,17,12,40");
        Check("width: fitting chooses nothing", ChosenOf(model), "-,-,-,-");
        model.SetCell(0, 0, "a much longer text");
        Check("width: stays while cells are filled in", model.GetColumnWidth(0), 8);

        var shown = Sheet(new[] { "Total", "Due" }, new[] { "=REPT(\"x\", 20)", "2026-03-04" });
        shown.SetColumnFormat(1, ColumnFormat.Date("dd mmm yyyy"));
        Check("width: goes by what is shown", Widths(shown), "20,11");

        var ids = Sheet(new[] { "A" }, new[] { "1" });
        RowIds.Ensure(ids);
        Check("width: room for an ID", ids.GetColumnWidth(1), 36);

        var late = new GridModel();
        late.AddColumn("A", 20);
        Check("width: to start with", $"{Widths(late)} {ChosenOf(late)}", "20 -");
    }

    private static void Chosen()
    {
        var model = Sheet(new[] { "Qty", "Text" }, new[] { "1", new string('x', 60) });
        int told = 0;
        model.StructureChanged += (_, _) => told++;
        model.SetColumnWidth(0, 24);
        model.SetColumnWidth(0, 24);
        Check("width: chosen, told once", $"{Widths(model)} {ChosenOf(model)} {told}", "24,40 24,- 1");
        model.SetColumnWidth(0, 0);
        Check("width: at least one character", model.GetColumnWidth(0), 1);
        model.SetColumnWidth(0, 9999);
        Check("width: at most", model.GetColumnWidth(0), GridColumn.MaxWidth);
        model.SetColumnWidth(0, null);
        Check("width: left to the column again", $"{Widths(model)} {ChosenOf(model)}", "8,40 -,-");

        model.FitColumn(1);
        Check("fit: all of a long text, which is a choice", $"{Widths(model)} {ChosenOf(model)}", "8,60 -,60");
        model.SetCell(0, 1, "fifteen letters");
        model.FitColumn(1);
        Check("fit: what it would get by itself is none", $"{Widths(model)} {ChosenOf(model)}", "8,15 -,-");

        model.SetRowHeight(0, 3);
        Check("height: in lines", model.GetRowHeight(0), 3);
        model.SetRowHeight(0, -5);
        Check("height: automatic", model.GetRowHeight(0), 0);
    }

    private static void ThroughChanges()
    {
        var model = Sheet(new[] { "A", "B", "C" }, new[] { "1", "2", "3" });
        model.SetColumnWidth(1, 24);
        _ = Widths(model);
        model.SetCell(0, 0, "longer than before");
        Check("width: a copy looks the same", $"{Widths(model.Clone())} {ChosenOf(model.Clone())}", "8,24,8 -,24,-");
        model.RenameColumn(1, "Bee");
        model.InsertColumn(0, "New column here");
        Check("width: goes along with its column", Widths(model), "17,8,24,8");
        model.RemoveColumn(1);
        Check("width: goes with its column", Widths(model), "17,24,8");

        var column = Sheet(new[] { "Column1" }).Columns[0];
        Check("width: is no setting up of a placeholder", ExternalPull.IsPlaceholder(column with { Width = 30 }), true);
    }

    private static void InText()
    {
        var model = Sheet(new[] { "A", "Due" }, new[] { "1", "2026-03-04" });
        model.SetColumnWidth(0, 24);
        model.SetColumnFormat(1, ColumnFormat.Date());
        model.SetColumnWidth(1, 15);
        string text = GridTomlSerializer.Serialize(model);
        Check("text: widths", text.StartsWith("[columns]\r\nA = { width = 24 }\r\nDue = { type = \"date\", format = \"short\", width = 15 }\r\n"), true);
        var back = GridTomlSerializer.Deserialize(text);
        Check("text: read back", $"{ChosenOf(back)} {GridTomlSerializer.Serialize(back) == text}", "24,15 True");
        Check("text: inline table", ChosenOf(GridTomlSerializer.Deserialize("columns = { A = { width = 30 } }\n[[rows]]\nA = \"1\"\nB = \"2\"")), "30,-");

        model.SetCell(0, 0, "a text of some length");
        Check("text: taking a width out leaves it to the column",
            Widths(GridTomlSerializer.Deserialize(text.Replace("A = { width = 24 }\r\n", ""), model)), "8,15");
        var plain = Sheet(new[] { "A" }, new[] { "1" });
        _ = Widths(plain);
        Check("text: applying it doesn't fit anew",
            Widths(GridTomlSerializer.Deserialize("[[rows]]\nA = \"a much longer text\"\nB = \"a much longer text\"", plain)), "8,18");

        foreach (string wrong in new[] { "0", "256", "-3", "2.5", "\"wide\"" })
        {
            string source = $"[columns]\nA = {{ width = {wrong} }}\n[[rows]]\nA = \"1\"";
            string told = "accepted";
            try { GridTomlSerializer.Deserialize(source); }
            catch (Exception ex) { told = GridTomlSerializer.FormatErrorMessage(ex); }
            Check($"text: width {wrong} is refused", told.Contains("whole number of characters from 1 to 255"), true);
        }
        Check("text: a wrong width in a file is passed over",
            GridTomlSerializer.ParseColumnSettings("{ default = \"x\", width = 0 }") is { Default: "x", Width: null }, true);

        string export = GridTomlSerializer.Serialize(model, 10, (_, _) => null);
        Check("text: an AI is not told", $"{export.Contains("width")} {export.Contains("type = \"date\"")} {export.Contains("A = {")}", "False True False");
    }

    private static void InFiles(string dir, string extension)
    {
        string path = Path.Combine(dir, "book." + extension);
        var model = Sheet(new[] { "A", "Text", "ID" }, new[] { "1", "some words here", "r1" });
        var document = new Document(new[] { new TableEntry("T", model) });
        document.Save(path);
        model.SetColumnWidth(0, 24);
        Check($"file, {extension}: a width alone is nothing to ask about", document.IsDirty, false);
        document.Save(path);

        var opened = Document.Open(path);
        Check($"file, {extension}: chosen and fitted", $"{Widths(opened.Tables[0].Model)} {ChosenOf(opened.Tables[0].Model)} {opened.IsDirty}",
            "24,15,8 24,-,- False");
        opened.Tables[0].Model.SetColumnWidth(0, null);
        opened.Save(path);
        Check($"file, {extension}: no longer chosen", ChosenOf(Document.Open(path).Tables[0].Model), "-,-,-");
    }

    /// <summary>A file with a table_meta of its own can't hold settings. Widths are not worth refusing to save for.</summary>
    private static void BesideAnotherMetaTable(string dir)
    {
        string path = Path.Combine(dir, "other.db");
        using (var connection = new SQLiteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE table_meta(x TEXT); CREATE TABLE T(A TEXT, ID TEXT); INSERT INTO T VALUES('1', 'r1');";
            command.ExecuteNonQuery();
        }

        string Save(Action<GridModel> change)
        {
            var document = Document.Open(path);
            change(document.Tables.First(t => t.Name == "T").Model);
            try { document.Save(path); }
            catch (InvalidOperationException) { return "refused"; }
            return "saved";
        }
        Check("file: widths beside another table_meta", Save(m => m.SetColumnWidth(0, 24)), "saved");
        Check("file: formats beside another table_meta", Save(m => m.SetColumnFormat(0, ColumnFormat.Date())), "refused");
    }
}
