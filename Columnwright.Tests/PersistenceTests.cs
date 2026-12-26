using System.IO.Compression;
using System.Text;

namespace Columnwright;

/// <summary>Tests for .clrs (SQLite) and .clrz (TOML zip archive) persistence.</summary>
internal static class PersistenceTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        ClrsRoundTrip();
        ClrsTableOrder();
        ClrsClosedTables();
        ClrsOtherProgramsTable();
        ClrsOtherProgramsTypes();
        ClrsFailedSaves();
        ClrzInMemoryRoundTrip();
        ClrzRoundTripAndZipLayout();
        ClrzEdgeCases();
        ColumnwrightFileMark();
        NamesToOffer();
    }

    private static void NamesToOffer()
    {
        Check("name to offer: an old database", FileTypes.NameToOffer("my.budget.xlrs"), "my.budget.clrs");
        Check("name to offer: an old archive", FileTypes.NameToOffer("budget.XLRZ"), "budget.clrz");
        Check("name to offer: a new one stays", FileTypes.NameToOffer("budget.clrz"), "budget.clrz");
        Check("name to offer: another program's stays", FileTypes.NameToOffer("budget.db"), "budget.db");
    }

    // Columnwright warns before saving over a database it didn't create, so it has to know its own.
    private static void ColumnwrightFileMark()
    {
        string dir = CreateTempDir();
        try
        {
            var model = new GridModel();
            model.AddColumn("A");
            model.AddRow(new[] { "1" });
            var tables = new[] { new TableEntry("T", model) };

            string own = Path.Combine(dir, "own.db");
            SqliteTableStore.Save(own, tables, overwriteTarget: true);
            Check("own: marked under any extension", SqliteTableStore.IsColumnwrightFile(own), true);
            SqliteTableStore.Save(own, tables, overwriteTarget: false);
            Check("own: still marked after a save in place", SqliteTableStore.IsColumnwrightFile(own), true);

            string other = Path.Combine(dir, "other.db");
            using (var connection = new System.Data.SQLite.SQLiteConnection($"Data Source={other};Pooling=False"))
            {
                connection.Open();
                using var create = connection.CreateCommand();
                create.CommandText = "CREATE TABLE T (A INTEGER)";
                create.ExecuteNonQuery();
            }
            Check("own: another program's database", SqliteTableStore.IsColumnwrightFile(other), false);
            SqliteTableStore.Save(other, tables, overwriteTarget: false);
            Check("own: saving over it doesn't claim it", SqliteTableStore.IsColumnwrightFile(other), false);

            foreach (string extension in new[] { "clrs", "clrz", "xlrs", "xlrz", "XLRS" })
            {
                string unmarked = Path.Combine(dir, $"unmarked-{extension}.{extension}");
                File.Copy(other, unmarked, overwrite: true); // xlrs and XLRS are one file on Windows
                Check($"own: an unmarked .{extension}", SqliteTableStore.IsColumnwrightFile(unmarked), true);
            }
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    private static void ClrsRoundTrip()
    {
        string dir = CreateTempDir();
        try
        {
            string path = Path.Combine(dir, "sample.clrs");
            var original = SampleTables.Create();
            SqliteTableStore.Save(path, original, overwriteTarget: true);

            var loaded = SqliteTableStore.Load(path);
            SameTables("clrs", loaded, original);

            // Saving in place writes the rows again, in another way than a new file.
            SqliteTableStore.Save(path, loaded, overwriteTarget: false);
            SameTables("clrs in place", SqliteTableStore.Load(path), original);
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    // Updating a file in place keeps each table where it was, so a changed tab order is stored beside them.
    private static void ClrsTableOrder()
    {
        string dir = CreateTempDir();
        try
        {
            static TableEntry Table(string name)
            {
                var model = new GridModel();
                model.AddColumn("A");
                model.AddRow(new[] { name });
                return new TableEntry(name, model);
            }
            static string Names(string file) => string.Join(",", SqliteTableStore.Load(file).Select(t => t.Name));

            string path = Path.Combine(dir, "order.clrs");
            TableEntry one = Table("One"), two = Table("Two"), three = Table("Three");

            SqliteTableStore.Save(path, new[] { one, two, three }, overwriteTarget: true);
            SqliteTableStore.Save(path, new[] { three, one, two }, overwriteTarget: false);
            Check("clrs order: reordered in place", Names(path), "Three,One,Two");

            SqliteTableStore.Save(path, new[] { one, two, three }, overwriteTarget: false);
            Check("clrs order: moved back", Names(path), "One,Two,Three");

            SqliteTableStore.Save(path, new[] { two, three, one }, overwriteTarget: true);
            Check("clrs order: new file", Names(path), "Two,Three,One");
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    // Saving over a file leaves in it the tables that are open, and those another program has added since.
    private static void ClrsClosedTables()
    {
        string dir = CreateTempDir();
        try
        {
            static TableEntry Table(string name)
            {
                var model = new GridModel();
                model.AddColumn("A");
                model.AddRow(new[] { name });
                model.SetValueDefinitions(new[] { new KeyValuePair<string, string>("Total", "COLUMN_SUM(A)") });
                return new TableEntry(name, model);
            }
            static string Names(string file) => string.Join(",", SqliteTableStore.Load(file).Select(t => t.Name));

            string path = Path.Combine(dir, "closed.clrs");
            TableEntry one = Table("One"), two = Table("Two"), three = Table("Three");
            SqliteTableStore.Save(path, new[] { one, two, three }, overwriteTarget: true);

            SqliteTableStore.Save(path, new[] { one, three }, overwriteTarget: false, new[] { "One", "Two", "Three" });
            Check("clrs closed: deleted", Names(path), "One,Three");
            Check("clrs closed: its settings too", Ask(path, "SELECT COUNT(*) FROM table_meta WHERE table_name = 'Two'"), 0L);

            var renamed = new TableEntry("Uno", one.Model);
            SqliteTableStore.Save(path, new[] { renamed, three }, overwriteTarget: false, new[] { "One", "Three" });
            Check("clrs closed: renamed, in its place", Names(path), "Uno,Three");
            Check("clrs closed: renamed, with its settings", SqliteTableStore.Load(path)[0].Model.ValueDefinitions.Count, 1);

            var capitals = new TableEntry("UNO", one.Model);
            SqliteTableStore.Save(path, new[] { capitals, three }, overwriteTarget: false, new[] { "Uno", "Three" });
            Check("clrs closed: renamed in capitals only", Names(path), "UNO,Three");
            Check("clrs closed: capitals, with its rows", SqliteTableStore.Load(path)[0].Model.GetSource(0, 0), "One");
            Check("clrs closed: capitals, with its settings", SqliteTableStore.Load(path)[0].Model.ValueDefinitions.Count, 1);

            // Two tables that swapped names are both still open.
            SqliteTableStore.Save(path, new[] { new TableEntry("Three", one.Model), new TableEntry("UNO", three.Model) },
                overwriteTarget: false, new[] { "UNO", "Three" });
            Check("clrs closed: swapped", string.Join(",", SqliteTableStore.Load(path).Select(t => t.Name + "=" + t.Model.GetSource(0, 0))),
                "Three=One,UNO=Three");

            Ask(path, "CREATE TABLE Theirs (X TEXT)");
            SqliteTableStore.Save(path, new[] { new TableEntry("Three", one.Model) }, overwriteTarget: false, new[] { "UNO", "Three" });
            Check("clrs closed: another program's table stays", Names(path), "Three,Theirs");

            using (var snapshot = SqliteTableStore.CreateSavedSnapshot(path, new[] { new TableEntry("New", one.Model) }, new[] { "Three" }))
            using (var command = snapshot.CreateCommand())
            {
                command.CommandText = "SELECT group_concat(name) FROM (SELECT name FROM sqlite_master WHERE type = 'table' AND name <> 'table_meta' ORDER BY name)";
                Check("clrs closed: not there to query either", command.ExecuteScalar(), "New,Theirs");
            }
            Check("clrs closed: querying leaves the file alone", Names(path), "Three,Theirs");
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    // Saving over another program's table keeps its types, keys and indexes, and only adds the ID column.
    private static void ClrsOtherProgramsTable()
    {
        string dir = CreateTempDir();
        try
        {
            string path = Path.Combine(dir, "theirs.db");
            Ask(path, "CREATE TABLE T (K INTEGER PRIMARY KEY, Price REAL, Data BLOB, Note TEXT); CREATE INDEX byPrice ON T (Price); " +
                "INSERT INTO T VALUES (1, 2.5, x'CAFE', NULL), (2, 10, NULL, 'n')");
            const string Columns = "SELECT group_concat(name || ' ' || type || ' ' || pk, ', ') FROM pragma_table_info('T')";
            const string Index = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'byPrice'";

            var document = Document.Open(path);
            var model = document.Tables[0].Model;
            string Row(int row) => string.Join("|", Enumerable.Range(0, 4).Select(c => model.GetSource(row, c)));
            Check("theirs: numbers, binary data as hex, NULL as blank", Row(0), "1|2.5|CAFE|");
            Check("theirs: the second row", Row(1), "2|10||n");

            Check("theirs: an ID column is added", document.EnsureRowIds(), true);
            model.SetCell(0, 1, "3.5");
            document.Save(path);
            Check("theirs: types and key are kept", Ask(path, Columns), "K INTEGER 1, Price REAL 0, Data BLOB 0, Note TEXT 0, ID TEXT 0");
            Check("theirs: the index too", Ask(path, Index), 1L);
            Check("theirs: numbers stay numbers", Ask(path, "SELECT typeof(K) || ' ' || typeof(Price) || ' ' || Price FROM T WHERE K = 1"), "integer real 3.5");

            model.SetCell(1, 3, "again");
            document.Save(path); // now the file has the ID column already
            Check("theirs: kept by the next save as well", $"{Ask(path, Index)} {Ask(path, "SELECT Note FROM T WHERE K = 2")}", "1 again");
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    // A column can hold anything, whatever its type says. What is shown, copied and written back is what is stored.
    private static void ClrsOtherProgramsTypes()
    {
        var cases = new (string Type, string Sql, string Shown)[]
        {
            ("DATE", "'2024-03-05'", "2024-03-05"), ("DATE", "'05/03/2024'", "05/03/2024"), ("DATE", "'soon'", "soon"), ("DATE", "''", ""),
            ("DATE", "19787", "19787"), ("DATETIME", "'2024-03-05 10:20:30.123'", "2024-03-05 10:20:30.123"), ("TIMESTAMP", "1709634030", "1709634030"),
            ("INT", "3000000000", "3000000000"), ("TINYINT", "300", "300"), ("INTEGER", "9223372036854775807", "9223372036854775807"),
            ("INTEGER", "'n/a'", "n/a"), ("INTEGER", "''", ""), ("REAL", "10.0", "10"), ("REAL", "0.1", "0.1"), ("REAL", "'about 3'", "about 3"),
            ("DECIMAL(10,2)", "12.5", "12.5"), ("BOOLEAN", "1", "1"), ("BOOLEAN", "0", "0"), ("BOOLEAN", "'yes'", "yes"),
            ("GUID", "'not one'", "not one"), ("VARCHAR(4)", "'longer than four'", "longer than four"), ("TEXT", "'007'", "007"),
            ("BLOB", "x'0AFF'", "0AFF"), ("INTEGER", "x'0AFF'", "0AFF"), ("DATE", "NULL", "")
        };
        string dir = CreateTempDir();
        try
        {
            string path = Path.Combine(dir, "typed.db");
            Ask(path, $"CREATE TABLE T ({string.Join(", ", cases.Select((c, i) => $"\"c {i}\" {c.Type}"))}); " +
                $"INSERT INTO T VALUES ({string.Join(", ", cases.Select(c => c.Sql))})");
            string Stored(int column) => $"{Ask(path, $"SELECT typeof(\"c {column}\") || ' ' || quote(\"c {column}\") FROM T")}";
            var before = cases.Select((_, i) => Stored(i)).ToList();

            void Compare(string what, Document document)
            {
                for (int i = 0; i < cases.Length; i++)
                    Check($"typed, {what}: {cases[i].Sql} in {cases[i].Type}", document.Tables[0].Model.GetSource(0, i), cases[i].Shown);
            }
            var opened = Document.Open(path);
            Compare("opened", opened);
            Check("typed: names", opened.Tables[0].Model.Columns[3].Header, "c 3");

            opened.EnsureRowIds();
            opened.Save(path);
            for (int i = 0; i < cases.Length; i++)
                if (cases[i].Sql != "NULL" && !cases[i].Sql.StartsWith('x')) // these become text, as the user is told
                    Check($"typed, written back: {cases[i].Sql} in {cases[i].Type}", Stored(i), before[i]);

            foreach (string extension in new[] { "clrs", "clrz" })
            {
                string copy = Path.Combine(dir, "copy." + extension);
                opened.Save(copy);
                Compare("copied to " + extension, Document.Open(copy));
            }
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    // A table that another program calls table_meta leaves no place for settings. That comes to light when the rows have
    // been written already, so it also shows that a save which fails half way changes nothing.
    private static void ClrsFailedSaves()
    {
        string dir = CreateTempDir();
        try
        {
            string path = Path.Combine(dir, "clash.db");
            Ask(path, "CREATE TABLE T (A TEXT); INSERT INTO T VALUES ('before'); CREATE TABLE table_meta (X TEXT); INSERT INTO table_meta VALUES ('theirs')");
            string Stored() => $"{Ask(path, "SELECT A FROM T")} {Ask(path, "SELECT X FROM table_meta")}";
            string Save(IReadOnlyList<TableEntry> tables, bool overwriteTarget)
            {
                try { SqliteTableStore.Save(path, tables, overwriteTarget); return "saved"; }
                catch (InvalidOperationException ex) { return ex.Message.Contains("table_meta") ? "refused" : ex.Message; }
            }

            var tables = SqliteTableStore.Load(path);
            Check("clash: their table_meta is a table like any other", string.Join(",", tables.Select(t => t.Name)), "T,table_meta");
            tables[0].Model.SetCell(0, 0, "after");
            Check("clash: without settings there is none", $"{Save(tables, overwriteTarget: false)} {Stored()}", "saved after theirs");

            tables[0].Model.SetCell(0, 0, "lost");
            tables[0].Model.SetValueDefinitions(new[] { new KeyValuePair<string, string>("Total", "COLUMN_SUM(A)") });
            Check("clash: settings that can't be saved are not dropped silently", Save(tables, overwriteTarget: false), "refused");
            Check("clash: and the file is as it was", Stored(), "after theirs");

            Check("clash: nor in a new file", Save(tables, overwriteTarget: true), "refused");
            Check("clash: which doesn't replace the old one", Stored(), "after theirs");
            Check("clash: and leaves nothing behind", string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName)), "clash.db");
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    private static void ClrzInMemoryRoundTrip()
    {
        var original = SampleTables.Create();
        byte[] bytes = TomlArchiveStore.SaveToBytes(original);
        var loaded = TomlArchiveStore.Load(bytes);
        Check("clrz memory: table count", loaded.Count, original.Count);
        for (int i = 0; i < original.Count; i++)
            Check($"clrz memory: table[{i}] name", loaded[i].Name, original[i].Name);
    }

    private static void ClrzRoundTripAndZipLayout()
    {
        string dir = CreateTempDir();
        try
        {
            string path = Path.Combine(dir, "sample.clrz");
            var original = SampleTables.Create();
            TomlArchiveStore.Save(path, original);

            // Inspect the zip archive directly: one global.toml + one local .toml per table.
            using (var zip = ZipFile.OpenRead(path))
            {
                Check("clrz: entry count", zip.Entries.Count, original.Count + 1);
                Check("clrz: has global.toml", zip.GetEntry(TomlArchiveStore.GlobalEntryName) != null, true);

                var tableEntries = zip.Entries
                    .Where(e => !string.Equals(e.FullName, TomlArchiveStore.GlobalEntryName, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Check("clrz: local table file count", tableEntries.Count, original.Count);

                for (int i = 0; i < original.Count; i++)
                {
                    using var reader = new StreamReader(tableEntries[i].Open(), Encoding.UTF8);
                    string actualToml = reader.ReadToEnd();
                    string expectedToml = GridTomlSerializer.Serialize(original[i].Model);
                    Check($"clrz: local toml matches text view ({original[i].Name})", actualToml, expectedToml);
                }
            }

            var loaded = TomlArchiveStore.Load(path);
            FunctionLibrary.Apply(loaded);

            SameTables("clrz", loaded, original);        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    private static void ClrzEdgeCases()
    {
        string dir = CreateTempDir();
        try
        {
            // Table names that collide with global.toml, have slashes, or differ only by case.
            var t1 = new GridModel();
            t1.AddColumn("Name");
            t1.AddRow(new[] { "==literal" });

            var t2 = new GridModel();
            t2.AddColumn("Val");
            t2.AddRow(new[] { "=1 + 2" });

            var t3 = new GridModel();
            t3.AddColumn("Val");
            t3.AddRow(new[] { "three" });

            var empty = new GridModel();

            var tables = new[]
            {
                new TableEntry("global", t1),
                new TableEntry("Sales / Q1", t2),
                new TableEntry("sales _ Q1", t3),
                new TableEntry("EmptySheet", empty)
            };

            string path = Path.Combine(dir, "edges.clrz");
            TomlArchiveStore.Save(path, tables);
            var loaded = TomlArchiveStore.Load(path);

            Check("clrz edges: count", loaded.Count, 4);
            Check("clrz edges: global table name", loaded[0].Name, "global");
            Check("clrz edges: escaped literal", loaded[0].Model.GetSource(0, 0), "==literal");
            Check("clrz edges: slash table name", loaded[1].Name, "Sales / Q1");
            Check("clrz edges: formula cell", loaded[1].Model.GetCell(0, 0), "3");
            Check("clrz edges: collision table name", loaded[2].Name, "sales _ Q1");
            Check("clrz edges: collision table value", loaded[2].Model.GetSource(0, 0), "three");
            Check("clrz edges: empty table name", loaded[3].Name, "EmptySheet");
            Check("clrz edges: empty table rows", loaded[3].Model.RowCount, 0);

            // Missing global.toml should throw InvalidDataException.
            string badPath = Path.Combine(dir, "bad.clrz");
            using (var zip = ZipFile.Open(badPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("tables/only.toml");
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write("[[rows]]\r\nA = \"1\"");
            }

            bool threw = false;
            try { TomlArchiveStore.Load(badPath); }
            catch (InvalidDataException) { threw = true; }
            Check("clrz edges: missing global.toml throws", threw, true);
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    /// <summary>Everything that a file has to bring back: the cells as typed, and each table's settings.</summary>
    private static void SameTables(string file, IReadOnlyList<TableEntry> actual, IReadOnlyList<TableEntry> expected)
    {
        Check($"{file}: the tables", string.Join(",", actual.Select(t => t.Name)), string.Join(",", expected.Select(t => t.Name)));
        if (actual.Count != expected.Count) return;

        // A database gives definitions back by name, not in the order they were written.
        static string Sorted(IEnumerable<KeyValuePair<string, string>> definitions) =>
            string.Join("\n", definitions.Select(d => $"{d.Key}: {d.Value}").Order(StringComparer.Ordinal));
        static string Columns(GridModel m) => string.Join("\n", m.Columns.Select(c => $"{c.Header}: {GridTomlSerializer.SerializeColumnSettings(c)}"));

        for (int i = 0; i < expected.Count; i++)
        {
            string table = $"{file}: {expected[i].Name}";
            GridModel a = actual[i].Model, e = expected[i].Model;
            Check($"{table}, columns", Columns(a), Columns(e));
            Check($"{table}, rows", a.RowCount, e.RowCount);
            Check($"{table}, functions", Sorted(a.FunctionDefinitions), Sorted(e.FunctionDefinitions));
            Check($"{table}, values", Sorted(a.ValueDefinitions), Sorted(e.ValueDefinitions));
            Check($"{table}, validations", Sorted(a.ValidationDefinitions), Sorted(e.ValidationDefinitions));
            Check($"{table}, external source", a.External?.ToToml(), e.External?.ToToml());
            Check($"{table}, order", a.RowOrder, e.RowOrder);
            if (a.RowCount != e.RowCount || a.ColumnCount != e.ColumnCount) continue;

            var different = from r in Enumerable.Range(0, e.RowCount)
                            from c in Enumerable.Range(0, e.ColumnCount)
                            where a.GetSource(r, c) != e.GetSource(r, c)
                            select $"[{r},{c}] {a.GetSource(r, c)} instead of {e.GetSource(r, c)}";
            Check($"{table}, first cell that differs", different.FirstOrDefault(), null);
        }
    }

    /// <summary>Runs SQL on a file, which is created if need be, and gives the first value of the answer.</summary>
    private static object? Ask(string file, string sql)
    {
        using var connection = SqliteTableStore.OpenConnection(file);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ColumnwrightTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void CleanupTempDir(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { /* best-effort cleanup */ }
    }
}
