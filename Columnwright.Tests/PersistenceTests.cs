using System.IO.Compression;
using System.Text;

namespace Columnwright;

/// <summary>Tests for .xlrs (SQLite) and .xlrz (TOML zip archive) persistence.</summary>
internal static class PersistenceTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        XlrsRoundTrip();
        XlrsTableOrder();
        XlrsClosedTables();
        XlrzInMemoryRoundTrip();
        XlrzRoundTripAndZipLayout();
        XlrzEdgeCases();
        ColumnwrightFileMark();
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

            string older = Path.Combine(dir, "older.xlrs");
            File.Copy(other, older);
            Check("own: an unmarked .xlrs", SqliteTableStore.IsColumnwrightFile(older), true);
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    private static void XlrsRoundTrip()
    {
        string dir = CreateTempDir();
        try
        {
            string path = Path.Combine(dir, "sample.xlrs");
            var original = SampleTables.Create();
            SqliteTableStore.Save(path, original, overwriteTarget: true);

            var loaded = SqliteTableStore.Load(path);
            Check("xlrs: table count", loaded.Count, original.Count);
            for (int i = 0; i < original.Count; i++)
            {
                Check($"xlrs: table[{i}] name", loaded[i].Name, original[i].Name);
                Check($"xlrs: table[{i}] rows", loaded[i].Model.RowCount, original[i].Model.RowCount);
                Check($"xlrs: table[{i}] cols", loaded[i].Model.ColumnCount, original[i].Model.ColumnCount);
            }
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    // Updating a file in place keeps each table where it was, so a changed tab order is stored beside them.
    private static void XlrsTableOrder()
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

            string path = Path.Combine(dir, "order.xlrs");
            TableEntry one = Table("One"), two = Table("Two"), three = Table("Three");

            SqliteTableStore.Save(path, new[] { one, two, three }, overwriteTarget: true);
            SqliteTableStore.Save(path, new[] { three, one, two }, overwriteTarget: false);
            Check("xlrs order: reordered in place", Names(path), "Three,One,Two");

            SqliteTableStore.Save(path, new[] { one, two, three }, overwriteTarget: false);
            Check("xlrs order: moved back", Names(path), "One,Two,Three");

            SqliteTableStore.Save(path, new[] { two, three, one }, overwriteTarget: true);
            Check("xlrs order: new file", Names(path), "Two,Three,One");
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    // Saving over a file leaves in it the tables that are open, and those another program has added since.
    private static void XlrsClosedTables()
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

            string path = Path.Combine(dir, "closed.xlrs");
            TableEntry one = Table("One"), two = Table("Two"), three = Table("Three");
            SqliteTableStore.Save(path, new[] { one, two, three }, overwriteTarget: true);

            SqliteTableStore.Save(path, new[] { one, three }, overwriteTarget: false, new[] { "One", "Two", "Three" });
            Check("xlrs closed: deleted", Names(path), "One,Three");
            Check("xlrs closed: its settings too", Ask(path, "SELECT COUNT(*) FROM table_meta WHERE table_name = 'Two'"), 0L);

            var renamed = new TableEntry("Uno", one.Model);
            SqliteTableStore.Save(path, new[] { renamed, three }, overwriteTarget: false, new[] { "One", "Three" });
            Check("xlrs closed: renamed, in its place", Names(path), "Uno,Three");
            Check("xlrs closed: renamed, with its settings", SqliteTableStore.Load(path)[0].Model.ValueDefinitions.Count, 1);

            var capitals = new TableEntry("UNO", one.Model);
            SqliteTableStore.Save(path, new[] { capitals, three }, overwriteTarget: false, new[] { "Uno", "Three" });
            Check("xlrs closed: renamed in capitals only", Names(path), "UNO,Three");
            Check("xlrs closed: capitals, with its rows", SqliteTableStore.Load(path)[0].Model.GetSource(0, 0), "One");
            Check("xlrs closed: capitals, with its settings", SqliteTableStore.Load(path)[0].Model.ValueDefinitions.Count, 1);

            // Two tables that swapped names are both still open.
            SqliteTableStore.Save(path, new[] { new TableEntry("Three", one.Model), new TableEntry("UNO", three.Model) },
                overwriteTarget: false, new[] { "UNO", "Three" });
            Check("xlrs closed: swapped", string.Join(",", SqliteTableStore.Load(path).Select(t => t.Name + "=" + t.Model.GetSource(0, 0))),
                "Three=One,UNO=Three");

            Ask(path, "CREATE TABLE Theirs (X TEXT)");
            SqliteTableStore.Save(path, new[] { new TableEntry("Three", one.Model) }, overwriteTarget: false, new[] { "UNO", "Three" });
            Check("xlrs closed: another program's table stays", Names(path), "Three,Theirs");

            using (var snapshot = SqliteTableStore.CreateSavedSnapshot(path, new[] { new TableEntry("New", one.Model) }, new[] { "Three" }))
            using (var command = snapshot.CreateCommand())
            {
                command.CommandText = "SELECT group_concat(name) FROM (SELECT name FROM sqlite_master WHERE type = 'table' AND name <> 'table_meta' ORDER BY name)";
                Check("xlrs closed: not there to query either", command.ExecuteScalar(), "New,Theirs");
            }
            Check("xlrs closed: querying leaves the file alone", Names(path), "Three,Theirs");
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    private static void XlrzInMemoryRoundTrip()
    {
        var original = SampleTables.Create();
        byte[] bytes = TomlArchiveStore.SaveToBytes(original);
        var loaded = TomlArchiveStore.Load(bytes);
        Check("xlrz memory: table count", loaded.Count, original.Count);
        for (int i = 0; i < original.Count; i++)
            Check($"xlrz memory: table[{i}] name", loaded[i].Name, original[i].Name);
    }

    private static void XlrzRoundTripAndZipLayout()
    {
        string dir = CreateTempDir();
        try
        {
            string path = Path.Combine(dir, "sample.xlrz");
            var original = SampleTables.Create();
            TomlArchiveStore.Save(path, original);

            // Inspect the zip archive directly: one global.toml + one local .toml per table.
            using (var zip = ZipFile.OpenRead(path))
            {
                Check("xlrz: entry count", zip.Entries.Count, original.Count + 1);
                Check("xlrz: has global.toml", zip.GetEntry(TomlArchiveStore.GlobalEntryName) != null, true);

                var tableEntries = zip.Entries
                    .Where(e => !string.Equals(e.FullName, TomlArchiveStore.GlobalEntryName, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Check("xlrz: local table file count", tableEntries.Count, original.Count);

                for (int i = 0; i < original.Count; i++)
                {
                    using var reader = new StreamReader(tableEntries[i].Open(), Encoding.UTF8);
                    string actualToml = reader.ReadToEnd();
                    string expectedToml = GridTomlSerializer.Serialize(original[i].Model);
                    Check($"xlrz: local toml matches text view ({original[i].Name})", actualToml, expectedToml);
                }
            }

            var loaded = TomlArchiveStore.Load(path);
            FunctionLibrary.Apply(loaded);

            Check("xlrz: loaded table count", loaded.Count, original.Count);
            for (int i = 0; i < original.Count; i++)
            {
                Check($"xlrz: table[{i}] name", loaded[i].Name, original[i].Name);
                Check($"xlrz: table[{i}] rows", loaded[i].Model.RowCount, original[i].Model.RowCount);
                Check($"xlrz: table[{i}] cols", loaded[i].Model.ColumnCount, original[i].Model.ColumnCount);
                Check($"xlrz: table[{i}] functions", loaded[i].Model.FunctionDefinitions.Count, original[i].Model.FunctionDefinitions.Count);
                Check($"xlrz: table[{i}] validations", loaded[i].Model.ValidationDefinitions.Count, original[i].Model.ValidationDefinitions.Count);

                for (int r = 0; r < original[i].Model.RowCount; r++)
                {
                    for (int c = 0; c < original[i].Model.ColumnCount; c++)
                    {
                        string expectedSource = original[i].Model.GetSource(r, c);
                        string actualSource = loaded[i].Model.GetSource(r, c);
                        if (!string.Equals(actualSource, expectedSource, StringComparison.Ordinal))
                        {
                            Check($"xlrz: {original[i].Name}[{r},{c}] source", actualSource, expectedSource);
                            goto NextTable;
                        }
                    }
                }
                Check($"xlrz: {original[i].Name} all cells match", true, true);
                NextTable:;
            }
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    private static void XlrzEdgeCases()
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

            string path = Path.Combine(dir, "edges.xlrz");
            TomlArchiveStore.Save(path, tables);
            var loaded = TomlArchiveStore.Load(path);

            Check("xlrz edges: count", loaded.Count, 4);
            Check("xlrz edges: global table name", loaded[0].Name, "global");
            Check("xlrz edges: escaped literal", loaded[0].Model.GetSource(0, 0), "==literal");
            Check("xlrz edges: slash table name", loaded[1].Name, "Sales / Q1");
            Check("xlrz edges: formula cell", loaded[1].Model.GetCell(0, 0), "3");
            Check("xlrz edges: collision table name", loaded[2].Name, "sales _ Q1");
            Check("xlrz edges: collision table value", loaded[2].Model.GetSource(0, 0), "three");
            Check("xlrz edges: empty table name", loaded[3].Name, "EmptySheet");
            Check("xlrz edges: empty table rows", loaded[3].Model.RowCount, 0);

            // Missing global.toml should throw InvalidDataException.
            string badPath = Path.Combine(dir, "bad.xlrz");
            using (var zip = ZipFile.Open(badPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("tables/only.toml");
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write("[[rows]]\r\nA = \"1\"");
            }

            bool threw = false;
            try { TomlArchiveStore.Load(badPath); }
            catch (InvalidDataException) { threw = true; }
            Check("xlrz edges: missing global.toml throws", threw, true);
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
