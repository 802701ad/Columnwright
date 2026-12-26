using System.Data.SQLite;

namespace Columnwright;

/// <summary>The open document: its file, its unsaved changes, its tables, and undo. All without a window.</summary>
internal static class DocumentTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        NewAndClosed();
        Dirty();
        TablesSeeEachOther();
        LibraryFunctions();
        UndoAndRedo();
        UndoAndSaving();
        NestedAndFailedChanges();

        string dir = Path.Combine(Path.GetTempPath(), "ColumnwrightTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            SaveAndOpen(dir, "clrs");
            SaveAndOpen(dir, "clrz");
            SaveAndOpen(dir, "xlrs"); // the extensions they used to have
            SaveAndOpen(dir, "xlrz");
            TablesInFile(dir);
            OtherPrograms(dir);
            FailedSave(dir);
            Snapshot(dir);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static GridModel Sheet(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (var column in columns) model.AddColumn(column);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    private static GridModel One(string value) => Sheet(new[] { "A", "ID" }, new[] { value, "r" + value });

    private static Document With(params (string Name, GridModel Model)[] tables) =>
        new(tables.Select(t => new TableEntry(t.Name, t.Model)).ToList());

    private static string Names(Document document) => string.Join(",", document.Tables.Select(t => t.Name));

    private static void Change(Document document, Action change, string label = "change") =>
        document.Change(label, change, _ => "view");

    private static void NewAndClosed()
    {
        var closed = Document.Closed();
        Check("document: closed", $"{closed.IsOpen} {closed.Tables.Count} {closed.IsDirty} {closed.FilePath}", "False 0 False ");

        var document = With(("Sheet1", One("1")), ("SHEET2", One("2")));
        Check("document: new", $"{document.IsOpen} {document.IsDirty} {document.IsForeign} {document.IsArchive} {document.Name}",
            "True False False False Untitled");
        Check("document: new has no folder", document.Folder, null);
        Check("document: new is no file", document.IsFile("Untitled"), false);
        Check("document: next name", document.UnusedName(), "Sheet3");
        Check("document: find", document.Find("sheet2") == document.Tables[1].Model, true);
        Check("document: find nothing", document.Find("Sheet3"), null);
    }

    private static void Dirty()
    {
        var kept = One("1");
        var gone = One("2");
        var document = With(("Kept", kept), ("Gone", gone));
        int dirtied = 0, cells = 0;
        document.DirtyChanged += () => dirtied++;
        document.CellChanged += (_, _) => cells++;

        kept.SetCell(0, 0, "5");
        kept.SetCell(0, 0, "6");
        Check("document: a cell makes it dirty, told once", $"{document.IsDirty} {dirtied} {cells}", "True 1 2");

        document.Remove(gone);
        gone.SetCell(0, 0, "5");
        Check("document: a table taken out is no longer listened to", cells, 2);

        var other = One("7");
        document.Replace(kept, other);
        kept.SetCell(0, 0, "8");
        other.SetCell(0, 0, "9");
        Check("document: nor one that was replaced", cells, 3);

        var ids = With(("T", Sheet(new[] { "A" }, new[] { "1" })));
        Check("document: IDs are added", $"{ids.EnsureRowIds()} {ids.IsDirty}", "True True");
        Check("document: once", ids.EnsureRowIds(), false);
    }

    private static void TablesSeeEachOther()
    {
        var orders = Sheet(new[] { "Product", "Cost", "Link", "ID" }, new[] { "r10", "=LookupByID(Product).A", "", "o1" });
        var document = With(("Orders", orders));
        Check("document: a lookup with nowhere to look", orders.GetCell(0, 1).StartsWith('#'), true);

        var products = One("10");
        document.Add("Products", products);
        Check("document: a table added can be looked up", orders.GetCell(0, 1), "10");

        var before = document.Tables;
        orders.SetColumnFormat(2, ColumnFormat.Link("Products"));
        document.Rename(products, "Goods");
        Check("document: rename", Names(document), "Orders,Goods");
        Check("document: rename points the links there", orders.LinkTarget(2) == products, true);
        Check("document: rename tells the table", products.TableName, "Goods");
        document.Reorder(new[] { products, orders });
        Check("document: reorder", Names(document), "Goods,Orders");
        Check("document: a list once taken stays", string.Join(",", before.Select(t => t.Name)), "Orders,Products");

        document.Replace(products, One("20"));
        Check("document: replace keeps name and place", Names(document), "Goods,Orders");
        Check("document: a lookup after a replacement", orders.GetCell(0, 1).StartsWith('#'), true); // its row is r20
        document.Remove(document.Find("Goods")!);
        Check("document: remove", Names(document), "Orders");
    }

    private static void LibraryFunctions()
    {
        var table = Sheet(new[] { "A", "B" }, new[] { "3", "=Twice(A)" });
        var document = With(("T", table));
        Check("document: no library", document.Library, null);

        var library = FunctionLibrary.CreateTable();
        document.Add("library", library);
        Check("document: library", document.Library == library, true);
        FunctionLibrary.Define(library, "Twice", "x => x * 2");
        Check("document: a function typed into the library", table.GetCell(0, 1), "6");
        library.SetCell(0, 1, "x => x * 3");
        Check("document: and changed there", table.GetCell(0, 1), "9");
        Change(document, () => FunctionLibrary.Remove(library, "Twice"));
        Check("document: and removed in a change", table.GetCell(0, 1).StartsWith('#'), true);
        document.Undo(() => "");
        Check("document: and back", document.Find("T")!.GetCell(0, 1), "9");
    }

    private static void UndoAndRedo()
    {
        var first = One("1");
        var document = With(("First", first));
        Check("document: nothing to undo", $"{document.CanUndo} {document.CanRedo} {document.Undo(() => "") == null}", "False False True");

        GridModel? copy = null;
        document.Change("add", () =>
        {
            document.Add("Second", One("2"));
            first.SetCell(0, 0, "changed");
        }, copyOf =>
        {
            copy = copyOf(first);
            Check("document: a table of another document has no copy", copyOf(copy) == copy, true);
            return "before";
        });
        Check("document: changed", $"{Names(document)} {document.IsDirty} {document.CanUndo}", "First,Second True True");

        var undone = document.Undo(() => "after");
        Check("document: undo gives back label and view", $"{undone!.Label} {undone.View}", "add before");
        Check("document: undo", $"{Names(document)} {document.Tables[0].Model.GetCell(0, 0)} {document.IsDirty}", "First 1 False");
        Check("document: the copy is the one the view was told of", document.Tables[0].Model == copy, true);

        int cells = 0;
        document.CellChanged += (_, _) => cells++;
        first.SetCell(0, 0, "elsewhere");
        Check("document: the tables undone are not listened to", $"{cells} {document.IsDirty}", "0 False");
        first.SetCell(0, 0, "changed");

        var redone = document.Redo(() => "before again");
        Check("document: redo gives back label and view", $"{redone!.Label} {redone.View}", "add after");
        Check("document: redo", $"{Names(document)} {document.Tables[0].Model.GetCell(0, 0)} {document.IsDirty}", "First,Second changed True");
        Check("document: redo brings back the tables themselves", document.Tables[0].Model == first, true);

        document.Undo(() => "");
        document.ForgetRedo();
        Check("document: redo forgotten", document.CanRedo, false);
        Change(document, () => { });
        document.ForgetHistory();
        Check("document: history forgotten", document.CanUndo, false);

        document = With(("First", One("1")), ("Second", One("2")));
        document.Remember("move", _ => "");
        document.Reorder(document.Tables.Select(t => t.Model).Reverse());
        Check("document: remembering alone changes nothing", document.IsDirty, false);
        Check("document: but can be undone", document.Undo(() => "")!.Label, "move");
    }

    private static void UndoAndSaving()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ColumnwrightTests_{Guid.NewGuid():N}.clrs");
        try
        {
            var document = With(("T", One("1")));
            Change(document, () => document.Tables[0].Model.SetCell(0, 0, "2"));
            document.Save(path);
            Check("document: saved", document.IsDirty, false);
            document.Undo(() => "");
            Check("document: before the save is not what the file holds", document.IsDirty, true);
            document.Redo(() => "");
            Check("document: what was saved is", document.IsDirty, false);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void NestedAndFailedChanges()
    {
        var document = With(("T", One("1")));
        Change(document, () =>
        {
            Check("document: changing", document.IsChanging, true);
            Change(document, () => document.Add("U", One("2")), "inner");
            Check("document: still changing after a part of it", document.IsChanging, true);
        }, "outer");
        Check("document: a change within a change is one", $"{document.Undo(() => "")!.Label} {document.CanUndo} {Names(document)}", "outer False T");

        bool threw = false;
        try
        {
            Change(document, () =>
            {
                document.Add("Half", One("3"));
                throw new InvalidOperationException();
            });
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }
        Check("document: a change that fails half way", $"{threw} {document.IsChanging} {document.IsDirty}", "True False True");
        document.Undo(() => "");
        Check("document: can be taken back", Names(document), "T");
    }

    private static void SaveAndOpen(string dir, string extension)
    {
        string path = Path.Combine(dir, $"book.{extension}"), copy = Path.Combine(dir, $"copy.{extension}");
        var document = With(("T", One("1")), ("U", One("2")));
        document.MarkDirty();
        document.Save(path);
        Check($"document, {extension}: saved", $"{document.Name} {document.IsDirty} {document.IsArchive}", $"book.{extension} False {extension is "clrz" or "xlrz"}");
        Check($"document, {extension}: its folder", document.Folder, dir);
        Check($"document, {extension}: its file", $"{document.IsFile(path.ToUpperInvariant())} {document.IsFile(copy)}", "True False");

        var opened = Document.Open(path);
        Check($"document, {extension}: opened", $"{Names(opened)} {opened.IsOpen} {opened.IsDirty} {opened.IsForeign} {opened.Name}",
            $"T,U True False False book.{extension}");

        opened.Tables[0].Model.SetCell(0, 0, "new");
        opened.Save(copy);
        Check($"document, {extension}: goes on in the copy", $"{opened.Name} {opened.IsDirty}", $"copy.{extension} False");
        Check($"document, {extension}: the original is left", Document.Open(path).Tables[0].Model.GetCell(0, 0), "1");
        Check($"document, {extension}: the copy has it", Document.Open(copy).Tables[0].Model.GetCell(0, 0), "new");
    }

    private static void Execute(string path, string sql)
    {
        using var connection = new SQLiteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    // Saving in place drops the tables that were deleted here, not those that another program has added.
    private static void TablesInFile(string dir)
    {
        string path = Path.Combine(dir, "shared.clrs");
        var document = With(("T", One("1")), ("U", One("2")));
        document.Save(path);
        Execute(path, "CREATE TABLE Theirs (A)");
        document.Remove(document.Find("U")!);
        document.Save(path);
        Check("document: only its own tables are dropped", string.Join(",", Document.Open(path).Tables.Select(t => t.Name).Order()), "T,Theirs");

        // What has been added after a save counts as well.
        var later = One("3");
        document.Add("Later", later);
        document.Save(path);
        document.Remove(later);
        document.Save(path);
        Check("document: also one added since", string.Join(",", Document.Open(path).Tables.Select(t => t.Name).Order()), "T,Theirs");
    }

    private static void OtherPrograms(string dir)
    {
        string path = Path.Combine(dir, "other.db");
        Execute(path, "CREATE TABLE T (A INTEGER); INSERT INTO T VALUES (1)");
        var document = Document.Open(path);
        Check("document: another program's", document.IsForeign, true);
        document.Save(Path.Combine(dir, "mine.clrs"));
        Check("document: a copy is Columnwright's own", document.IsForeign, false);

        document = Document.Open(path);
        document.Save(path);
        Check("document: asked and answered", document.IsForeign, false);
        Check("document: until it is opened again", Document.Open(path).IsForeign, true);
    }

    private static void FailedSave(string dir)
    {
        string path = Path.Combine(dir, "good.clrs"), notAFolder = Path.Combine(dir, "file.txt");
        File.WriteAllText(notAFolder, "");
        var document = With(("T", One("1")));
        document.Save(path);
        document.Tables[0].Model.SetCell(0, 0, "2");
        foreach (string extension in new[] { "clrs", "clrz" })
        {
            bool threw = false;
            try { document.Save(Path.Combine(notAFolder, "book." + extension)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SQLiteException) { threw = true; }
            Check($"document: a failed save changes nothing, {extension}", $"{threw} {document.Name} {document.IsDirty}", "True good.clrs True");
        }

        bool missing = false;
        try { Document.Open(Path.Combine(dir, "missing.clrs")); }
        catch (FileNotFoundException) { missing = true; }
        Check("document: a missing file", $"{missing} {File.Exists(Path.Combine(dir, "missing.clrs"))}", "True False");
    }

    private static void Snapshot(string dir)
    {
        foreach (string extension in new[] { "clrs", "clrz" })
        {
            var document = With(("T", Sheet(new[] { "A", "B" }, new[] { "2", "=A * 2" })));
            document.Save(Path.Combine(dir, "snapshot." + extension));
            document.Tables[0].Model.SetCell(0, 0, "5");
            using var snapshot = document.CreateSqlSnapshot();
            using var command = snapshot.CreateCommand();
            command.CommandText = "SELECT B FROM T";
            Check($"document: SQL sees results, saved or not, {extension}", Convert.ToInt32(command.ExecuteScalar()), 10);
        }
    }
}
