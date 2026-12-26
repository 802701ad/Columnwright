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
            Check("clrs: table count", loaded.Count, original.Count);
            for (int i = 0; i < original.Count; i++)
            {
                Check($"clrs: table[{i}] name", loaded[i].Name, original[i].Name);
                Check($"clrs: table[{i}] rows", loaded[i].Model.RowCount, original[i].Model.RowCount);
                Check($"clrs: table[{i}] cols", loaded[i].Model.ColumnCount, original[i].Model.ColumnCount);
            }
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
            static object? Ask(string file, string sql)
            {
                using var connection = SqliteTableStore.OpenConnection(file);
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                return command.ExecuteScalar();
            }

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

            Check("clrz: loaded table count", loaded.Count, original.Count);
            for (int i = 0; i < original.Count; i++)
            {
                Check($"clrz: table[{i}] name", loaded[i].Name, original[i].Name);
                Check($"clrz: table[{i}] rows", loaded[i].Model.RowCount, original[i].Model.RowCount);
                Check($"clrz: table[{i}] cols", loaded[i].Model.ColumnCount, original[i].Model.ColumnCount);
                Check($"clrz: table[{i}] functions", loaded[i].Model.FunctionDefinitions.Count, original[i].Model.FunctionDefinitions.Count);
                Check($"clrz: table[{i}] validations", loaded[i].Model.ValidationDefinitions.Count, original[i].Model.ValidationDefinitions.Count);

                for (int r = 0; r < original[i].Model.RowCount; r++)
                {
                    for (int c = 0; c < original[i].Model.ColumnCount; c++)
                    {
                        string expectedSource = original[i].Model.GetSource(r, c);
                        string actualSource = loaded[i].Model.GetSource(r, c);
                        if (!string.Equals(actualSource, expectedSource, StringComparison.Ordinal))
                        {
                            Check($"clrz: {original[i].Name}[{r},{c}] source", actualSource, expectedSource);
                            goto NextTable;
                        }
                    }
                }
                Check($"clrz: {original[i].Name} all cells match", true, true);
                NextTable:;
            }
        }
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
