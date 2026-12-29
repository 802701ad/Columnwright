using System.Data.SQLite;
using System.Globalization;

namespace Columnwright;

/// <summary>Reads and writes a set of <see cref="TableEntry"/> as the tables of a SQLite database file.</summary>
/// <remarks>
/// <para>
/// Every cell is stored as one <c>TEXT</c> value holding its source: a formula is saved as typed (<c>=Qty * Price</c>),
/// and a literal that starts with '=' keeps its doubled escape (<c>==note</c>). The file therefore contains the formulas,
/// not their results; the SQL snapshot (see <see cref="CreateSavedSnapshot"/>) is written with results instead.
/// </para>
/// <para>
/// Per-table settings that aren't cell data live in one generic key/value table, <c>table_meta</c>, created only when
/// there is something to put in it. Its sections are <c>columns</c> (column formats), <c>functions</c> (a table's custom functions) and
/// <c>values</c> (its named values), <c>validations</c> (its validations) and <c>charts</c>, one row per entry: key = name, value = formula text;
/// <c>external</c> and <c>row_order</c> hold the section of that kind in the Text view as one entry. A table that has this
/// name but a different structure is left alone and is loaded as an ordinary sheet.
/// </para>
/// </remarks>
internal static class SqliteTableStore
{
    // "XLRS", kept in the database header (PRAGMA application_id) of every file written from scratch. It is the
    // extension the files used to have, and stays as it is so that they are all recognised.
    private const int ApplicationId = 0x584C5253;
    private const string MetaTableName = "table_meta";
    private const string FunctionsSection = "functions";
    private const string ValidationsSection = "validations";
    private const string ValuesSection = "values";
    private const string ColumnsSection = "columns";
    private const string ExternalSection = "external";
    private const string ChartsSection = "charts";
    private const string OrderSection = "order";        // where the table's tab is
    private const string RowOrderSection = "row_order"; // the order declared for its rows
    private static readonly string[] MetaColumns = { "table_name", "section", "key", "value" };

    /// <summary>Whether cells are written as their source text (a real save) or as what they display (a snapshot to query).</summary>
    private enum MetaTableState { Missing, Ours, Foreign }

    /// <summary>
    /// Whether Columnwright made this file: it has Columnwright's own extension (which covers files saved before
    /// they were marked) or the mark in its header. Saving over any other database can change what another program put
    /// there.
    /// </summary>
    public static bool IsColumnwrightFile(string path)
    {
        if (FileTypes.IsOwn(path)) return true;

        using var connection = OpenConnection(path, readOnly: true);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA application_id";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) == ApplicationId;
    }

    /// <summary>Reads every user table (in file order) into a <see cref="TableEntry"/>.</summary>
    public static IReadOnlyList<TableEntry> Load(string databasePath)
    {
        using var connection = OpenConnection(databasePath, readOnly: true);
        return Load(connection);
    }

    /// <summary>Reads every user table from an already-open SQLite connection.</summary>
    public static IReadOnlyList<TableEntry> Load(SQLiteConnection connection)
    {
        var tables = new List<TableEntry>();
        var tableNames = new List<string>();
        using (var tableCommand = connection.CreateCommand())
        {
            tableCommand.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY rowid";
            using var tableReader = tableCommand.ExecuteReader();
            while (tableReader.Read())
                tableNames.Add(tableReader.GetString(0));
        }

        // Our own metadata table is not a sheet. One that merely shares the name stays a sheet.
        var functions = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var validations = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var values = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var columns = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var external = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var rowOrders = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var charts = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
        if (GetMetaTableState(connection, null) == MetaTableState.Ours)
        {
            tableNames.RemoveAll(name => string.Equals(name, MetaTableName, StringComparison.OrdinalIgnoreCase));
            ReadSection(connection, FunctionsSection, functions);
            ReadSection(connection, ValidationsSection, validations);
            ReadSection(connection, ValuesSection, values);
            ReadSection(connection, ColumnsSection, columns);
            ReadSection(connection, ExternalSection, external);
            ReadSection(connection, ChartsSection, charts);
            ReadSection(connection, RowOrderSection, rowOrders);

            var order = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
            ReadSection(connection, OrderSection, order);
            if (order.Count > 0) // tables without a place, such as ones another program added, go last
                tableNames = tableNames.OrderBy(name => order.TryGetValue(name, out var place) &&
                    int.TryParse(place[0].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int at)
                        ? at
                        : int.MaxValue).ToList();
        }

        foreach (string tableName in tableNames)
        {
            functions.TryGetValue(tableName, out var definitions);
            var model = LoadTable(connection, tableName, definitions);
            if (values.TryGetValue(tableName, out var named))
                model.SetValueDefinitions(named);
            if (validations.TryGetValue(tableName, out var ownValidations))
                model.SetValidationDefinitions(ownValidations);
            if (columns.TryGetValue(tableName, out var formats))
                ApplyColumnFormats(model, formats);
            if (charts.TryGetValue(tableName, out var drawn))
                model.SetChartDefinitions(drawn
                    .Select(c => (c.Key, Chart: GridTomlSerializer.ParseChart(c.Value)))
                    .Where(c => c.Chart != null)
                    .Select(c => new KeyValuePair<string, ChartDefinition>(c.Key, c.Chart!)));
            if (external.TryGetValue(tableName, out var source))
                model.External = GridTomlSerializer.ParseExternal(source[0].Value);
            if (rowOrders.TryGetValue(tableName, out var rowOrder))
                model.SetRowOrder(GridTomlSerializer.ParseOrder(rowOrder[0].Value, model));
            tables.Add(new TableEntry(tableName, model));
        }

        RowOrders.ArrangeAll(tables);

        return tables;
    }

    private static void ApplyColumnFormats(GridModel model, IEnumerable<KeyValuePair<string, string>> formats)
    {
        foreach (var (name, text) in formats)
            for (int column = 0; column < model.ColumnCount; column++)
                if (string.Equals(model.Columns[column].Header, name, StringComparison.Ordinal))
                {
                    if (GridTomlSerializer.ParseColumnSettings(text) is not { } settings) continue;
                    model.SetColumnFormat(column, settings.Format);
                    model.SetColumnWidth(column, settings.Width);
                    if (column != model.IdColumn ||
                        (settings.Formula == null && (settings.Default == null || FormulaSyntax.IsFormula(settings.Default))))
                        model.SetColumnRules(column, settings.Formula, settings.Default);
                    if (settings.Declined != null) model.SetDeclinedValidations(column, settings.Declined);
                }
    }

    /// <summary>
    /// Writes the tables to <paramref name="databasePath"/>. With <paramref name="overwriteTarget"/> (or when the file
    /// does not exist) a fresh file is built beside the target and swapped in; otherwise the existing file is updated
    /// in place.
    /// </summary>
    /// <param name="tablesInFile">
    /// The tables the user knows the file to have: those read from it or last saved to it. When updating in place, the
    /// ones no longer in <paramref name="tables"/> (deleted, or renamed) are removed from the file. Any other table in it
    /// was put there by another program since, and is left alone.
    /// </param>
    /// <param name="check">
    /// Called when updating in place, once nobody else can write to the file and before anything is written. If it throws,
    /// the file stays as it is.
    /// </param>
    public static void Save(string databasePath, IReadOnlyList<TableEntry> tables, bool overwriteTarget,
        IEnumerable<string>? tablesInFile = null, Action? check = null)
    {
        if (overwriteTarget || !File.Exists(databasePath))
        {
            string directory = Path.GetDirectoryName(databasePath) ?? AppContext.BaseDirectory;
            Directory.CreateDirectory(directory);

            using var file = new FileReplacement(databasePath);
            using (var tempConnection = OpenConnection(file.TemporaryPath))
            {
                using (var mark = tempConnection.CreateCommand())
                {
                    mark.CommandText = $"PRAGMA application_id = {ApplicationId}";
                    mark.ExecuteNonQuery();
                }
                WriteTablesToConnection(tempConnection, tables, replaceExistingTables: true);
            }
            file.Commit();
            return;
        }

        using var connection = OpenConnection(databasePath);
        WriteTablesToConnection(connection, tables, replaceExistingTables: false, tablesInFile, check);
    }

    /// <summary>
    /// Removes the tables that are no longer open. One whose name changed only in its capitals is the same table to
    /// SQLite, so it is renamed.
    /// </summary>
    private static void RemoveClosedTables(
        SQLiteConnection connection, SQLiteTransaction? transaction, IReadOnlyList<TableEntry> tables, IEnumerable<string>? tablesInFile)
    {
        void Execute(string sql)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        foreach (string old in tablesInFile ?? Array.Empty<string>())
        {
            string? now = tables.FirstOrDefault(t => string.Equals(t.Name, old, StringComparison.OrdinalIgnoreCase))?.Name;
            if (now == old) continue;
            if (now == null)
            {
                Execute($"DROP TABLE IF EXISTS {SqliteRules.QuoteIdentifier(old)}");
            }
            else if (ReadColumnNames(connection, transaction, old).Count > 0)
            {
                string between = $"{old} {Guid.NewGuid():N}"; // SQLite refuses to go straight to a name that differs only in capitals
                Execute($"ALTER TABLE {SqliteRules.QuoteIdentifier(old)} RENAME TO {SqliteRules.QuoteIdentifier(between)}");
                Execute($"ALTER TABLE {SqliteRules.QuoteIdentifier(between)} RENAME TO {SqliteRules.QuoteIdentifier(now)}");
            }
        }
    }

    /// <summary>
    /// Builds the database state that saving the current tables would produce, entirely in memory, for running SQL
    /// against. Formula cells hold their computed results here (SQL over formula text would be meaningless), so this
    /// is deliberately not byte-for-byte what <see cref="Save"/> writes.
    /// </summary>
    public static SQLiteConnection CreateSavedSnapshot(string? databasePath, IReadOnlyList<TableEntry> tables,
        IEnumerable<string>? tablesInFile = null)
    {
        bool preserveExistingDatabase = !string.IsNullOrEmpty(databasePath) && File.Exists(databasePath);
        var snapshot = OpenConnection(":memory:");
        try
        {
            if (preserveExistingDatabase)
            {
                using var source = OpenConnection(databasePath!, readOnly: true);
                source.BackupDatabase(snapshot, "main", "main", -1, null, 0);
                RemoveClosedTables(snapshot, null, tables, tablesInFile);
            }

            ValueDatabase.Fill(snapshot, tables);
            return snapshot;
        }
        catch
        {
            snapshot.Dispose();
            throw;
        }
    }

    private static GridModel LoadTable(
        SQLiteConnection connection, string tableName, IEnumerable<KeyValuePair<string, string>>? functionDefinitions)
    {
        var model = new GridModel();

        // A definition that doesn't check out is kept as written (and shows #NAME? where it is called) rather than
        // refusing to open the file; the problems list is only of interest to someone editing the text.
        if (functionDefinitions != null)
            model.SetFunctionDefinitions(functionDefinitions);

        model.BeginUpdate();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM {SqliteRules.QuoteIdentifier(tableName)} LIMIT 0";
        using (var names = command.ExecuteReader())
            for (int column = 0; column < names.FieldCount; column++)
                model.AddColumn(names.GetName(column));

        // SQLite lets a column hold anything, whatever type it was declared with, but the reader converts a value to that
        // type: a DATE is written another way, a large INT comes out wrong, and text in either can fail. An expression has
        // no declared type, so the + (which does nothing else) has every value come as it is stored.
        string stored = string.Join(", ", model.Columns.Select(c => "+" + SqliteRules.QuoteIdentifier(c.Header)));
        // In the order the rows were written, where the table has rowids; without this SQLite may give any order.
        command.CommandText = $"SELECT {stored} FROM {SqliteRules.QuoteIdentifier(tableName)}{(RowIdName(connection, tableName) is { } id ? $" ORDER BY {id}" : string.Empty)}";

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var values = new string[reader.FieldCount];
            for (int column = 0; column < reader.FieldCount; column++)
            {
                object value = reader.GetValue(column);
                values[column] = value is byte[] bytes
                    ? Convert.ToHexString(bytes)
                    : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
            model.AddRow(values);
        }
        model.EndUpdate();
        return model;
    }

    /// <summary>A name that means the table's rowid, or null: it has none, or columns of its own by all three names.</summary>
    private static string? RowIdName(SQLiteConnection connection, string tableName)
    {
        foreach (string name in new[] { "rowid", "_rowid_", "oid" })
        {
            using var columns = connection.CreateCommand();
            columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info(@table) WHERE name = @name COLLATE NOCASE";
            columns.Parameters.AddWithValue("@table", tableName);
            columns.Parameters.AddWithValue("@name", name);
            if (Convert.ToInt64(columns.ExecuteScalar(), CultureInfo.InvariantCulture) > 0) continue;
            try
            {
                using var probe = connection.CreateCommand();
                probe.CommandText = $"SELECT {name} FROM {SqliteRules.QuoteIdentifier(tableName)} LIMIT 0";
                probe.ExecuteNonQuery();
                return name;
            }
            catch (SQLiteException) { return null; } // WITHOUT ROWID, or a virtual table
        }
        return null;
    }

    private static void WriteTablesToConnection(
        SQLiteConnection connection, IReadOnlyList<TableEntry> tables, bool replaceExistingTables,
        IEnumerable<string>? tablesInFile = null, Action? check = null)
    {
        using var transaction = connection.BeginTransaction(); // takes the right to write at once, not at the first change
        check?.Invoke();
        RemoveClosedTables(connection, transaction, tables, tablesInFile);

        foreach (var (tableName, model) in tables)
        {
            if (model.ColumnCount == 0) continue;

            string quotedTable = SqliteRules.QuoteIdentifier(tableName);
            bool preserveSchema = !replaceExistingTables &&
                (TableColumnsMatch(connection, transaction, tableName, model) ||
                 TryAddIdColumn(connection, transaction, tableName, model));

            if (preserveSchema)
            {
                using var deleteCommand = connection.CreateCommand();
                deleteCommand.Transaction = transaction;
                deleteCommand.CommandText = $"DELETE FROM {quotedTable}";
                deleteCommand.ExecuteNonQuery();
            }
            else
            {
                using var dropCommand = connection.CreateCommand();
                dropCommand.Transaction = transaction;
                dropCommand.CommandText = $"DROP TABLE IF EXISTS {quotedTable}";
                dropCommand.ExecuteNonQuery();

                string columnDefs = string.Join(", ", model.Columns.Select(c => $"{SqliteRules.QuoteIdentifier(c.Header)} TEXT"));
                using var createCommand = connection.CreateCommand();
                createCommand.Transaction = transaction;
                createCommand.CommandText = $"CREATE TABLE {quotedTable} ({columnDefs})";
                createCommand.ExecuteNonQuery();
            }

            string columnList = string.Join(", ", model.Columns.Select(c => SqliteRules.QuoteIdentifier(c.Header)));
            string paramList = string.Join(", ", Enumerable.Range(0, model.ColumnCount).Select(i => $"@p{i}"));

            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = $"INSERT INTO {quotedTable} ({columnList}) VALUES ({paramList})";
            for (int c = 0; c < model.ColumnCount; c++)
                insertCommand.Parameters.AddWithValue($"@p{c}", string.Empty);

            for (int r = 0; r < model.RowCount; r++)
            {
                for (int c = 0; c < model.ColumnCount; c++)
                    insertCommand.Parameters[c].Value = model.GetSource(r, c);
                insertCommand.ExecuteNonQuery();
            }
        }

        WriteMeta(connection, transaction, tables);

        transaction.Commit();
    }

    // ── table_meta ──────────────────────────────────────────────────────

    /// <summary>Whether the database has a metadata table, and whether it is ours (exactly the expected columns).</summary>
    private static MetaTableState GetMetaTableState(SQLiteConnection connection, SQLiteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info({SqliteRules.QuoteIdentifier(MetaTableName)})";
        using var reader = command.ExecuteReader();

        var columns = new List<string>();
        while (reader.Read())
            columns.Add(reader.GetString(1));

        if (columns.Count == 0) return MetaTableState.Missing;
        return columns.SequenceEqual(MetaColumns, StringComparer.OrdinalIgnoreCase)
            ? MetaTableState.Ours
            : MetaTableState.Foreign;
    }

    private static void ReadSection(
        SQLiteConnection connection, string section, Dictionary<string, List<KeyValuePair<string, string>>> byTable)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT table_name, key, value FROM {SqliteRules.QuoteIdentifier(MetaTableName)} WHERE section = @section ORDER BY table_name, key";
        command.Parameters.AddWithValue("@section", section);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            string table = reader.GetString(0);
            if (!byTable.TryGetValue(table, out var list))
                byTable[table] = list = new List<KeyValuePair<string, string>>();
            list.Add(new KeyValuePair<string, string>(reader.GetString(1), reader.GetString(2)));
        }
    }

    /// <summary>
    /// Whether the database lists the tables in another order than given. Updating a file in place keeps each table
    /// where it was, so an order the user changed has to be stored.
    /// </summary>
    private static bool StoredOrderDiffers(SQLiteConnection connection, SQLiteTransaction transaction, IReadOnlyList<TableEntry> tables)
    {
        var names = tables.Select(t => t.Name).ToList();
        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var stored = new List<string>();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY rowid";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            if (wanted.Contains(reader.GetString(0)))
                stored.Add(reader.GetString(0));
        return !stored.SequenceEqual(names, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Stores each written table's settings, and the order of the tables if the database doesn't already have it. The
    /// metadata table is only created when there is something to put in it, so a plain file stays free of it. Rows of
    /// tables that no longer exist are removed.
    /// </summary>
    private static void WriteMeta(SQLiteConnection connection, SQLiteTransaction transaction, IReadOnlyList<TableEntry> tables)
    {
        var written = tables.Where(t => t.Model.ColumnCount > 0).ToList();
        bool anyRules = written.Any(t => t.Model.FunctionDefinitions.Count > 0 || t.Model.ValidationDefinitions.Count > 0 ||
            t.Model.ValueDefinitions.Count > 0 || t.Model.ChartDefinitions.Count > 0 || t.Model.External != null || t.Model.RowOrder != null || t.Model.Columns.Any(GridTomlSerializer.HasRules));
        bool anyEntries = anyRules || written.Any(t => t.Model.Columns.Any(GridTomlSerializer.HasSettings));
        string meta = SqliteRules.QuoteIdentifier(MetaTableName);
        bool reordered = StoredOrderDiffers(connection, transaction, written);

        switch (GetMetaTableState(connection, transaction))
        {
            case MetaTableState.Foreign:
                if (anyRules) // widths alone are no reason to refuse
                    throw new InvalidOperationException(
                        $"The column formats, row orders, custom functions, values, validations and charts cannot be saved because the file already has a table named \"{MetaTableName}\" " +
                        "with a different structure. Rename that table and save again.");
                return;

            case MetaTableState.Missing:
                if (!anyEntries && !reordered) return;
                using (var create = connection.CreateCommand())
                {
                    create.Transaction = transaction;
                    create.CommandText =
                        $"CREATE TABLE {meta} (table_name TEXT NOT NULL, section TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL, " +
                        "PRIMARY KEY (table_name, section, key)) WITHOUT ROWID";
                    create.ExecuteNonQuery();
                }
                break;
        }

        foreach (var (tableName, model) in written)
        {
            WriteSection(connection, transaction, tableName, FunctionsSection, model.FunctionDefinitions);
            WriteSection(connection, transaction, tableName, ValidationsSection, model.ValidationDefinitions);
            WriteSection(connection, transaction, tableName, ValuesSection, model.ValueDefinitions);
            WriteSection(connection, transaction, tableName, ChartsSection, model.ChartDefinitions
                .Select(c => new KeyValuePair<string, string>(c.Key, c.Value.ToToml()))
                .ToList());
            WriteSection(connection, transaction, tableName, ColumnsSection, model.Columns
                .Where(GridTomlSerializer.HasSettings)
                .Select(c => new KeyValuePair<string, string>(c.Header, GridTomlSerializer.SerializeColumnSettings(c)))
                .ToList());
            WriteSection(connection, transaction, tableName, ExternalSection, model.External is { } source
                ? new[] { new KeyValuePair<string, string>("config", source.ToToml()) }
                : Array.Empty<KeyValuePair<string, string>>());
            WriteSection(connection, transaction, tableName, RowOrderSection, model.RowOrder is { } rowOrder
                ? new[] { new KeyValuePair<string, string>("config", rowOrder.ToToml()) }
                : Array.Empty<KeyValuePair<string, string>>());
        }

        using (var clearOrder = connection.CreateCommand())
        {
            clearOrder.Transaction = transaction;
            clearOrder.CommandText = $"DELETE FROM {meta} WHERE section = @section";
            clearOrder.Parameters.AddWithValue("@section", OrderSection);
            clearOrder.ExecuteNonQuery();
        }
        if (reordered)
            for (int i = 0; i < written.Count; i++)
                WriteSection(connection, transaction, written[i].Name, OrderSection,
                    new[] { new KeyValuePair<string, string>("position", i.ToString(CultureInfo.InvariantCulture)) });

        using var cleanup = connection.CreateCommand();
        cleanup.Transaction = transaction;
        cleanup.CommandText = $"DELETE FROM {meta} WHERE table_name NOT IN (SELECT name FROM sqlite_master WHERE type = 'table')";
        cleanup.ExecuteNonQuery();
    }

    /// <summary>Replaces one table's rows of one section of the metadata table.</summary>
    private static void WriteSection(
        SQLiteConnection connection, SQLiteTransaction transaction, string tableName, string section,
        IReadOnlyList<KeyValuePair<string, string>> entries)
    {
        string meta = SqliteRules.QuoteIdentifier(MetaTableName);
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = $"DELETE FROM {meta} WHERE table_name = @table AND section = @section";
            delete.Parameters.AddWithValue("@table", tableName);
            delete.Parameters.AddWithValue("@section", section);
            delete.ExecuteNonQuery();
        }

        foreach (var (name, value) in entries)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = $"INSERT OR REPLACE INTO {meta} (table_name, section, key, value) VALUES (@table, @section, @key, @value)";
            insert.Parameters.AddWithValue("@table", tableName);
            insert.Parameters.AddWithValue("@section", section);
            insert.Parameters.AddWithValue("@key", name);
            insert.Parameters.AddWithValue("@value", value);
            insert.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// When the only thing the stored table lacks is the ID column at the end, adds it in place, so the table keeps its
    /// types, keys and indexes instead of being dropped and recreated.
    /// </summary>
    private static bool TryAddIdColumn(SQLiteConnection connection, SQLiteTransaction transaction, string tableName, GridModel model)
    {
        string last = model.Columns[^1].Header;
        if (!RowIds.IsIdColumn(last)) return false;

        var existing = ReadColumnNames(connection, transaction, tableName);
        if (!existing.SequenceEqual(model.Columns.Take(model.ColumnCount - 1).Select(c => c.Header), StringComparer.Ordinal))
            return false;
        if (existing.Count == 0) return false;

        using var alter = connection.CreateCommand();
        alter.Transaction = transaction;
        alter.CommandText = $"ALTER TABLE {SqliteRules.QuoteIdentifier(tableName)} ADD COLUMN {SqliteRules.QuoteIdentifier(last)} TEXT";
        alter.ExecuteNonQuery();
        return true;
    }

    private static bool TableColumnsMatch(SQLiteConnection connection, SQLiteTransaction transaction, string tableName, GridModel model) =>
        ReadColumnNames(connection, transaction, tableName)
            .SequenceEqual(model.Columns.Select(c => c.Header), StringComparer.Ordinal);

    private static List<string> ReadColumnNames(SQLiteConnection connection, SQLiteTransaction? transaction, string tableName)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = $"PRAGMA table_info({SqliteRules.QuoteIdentifier(tableName)})";
        using var reader = cmd.ExecuteReader();

        var existingColumns = new List<string>();
        while (reader.Read())
            existingColumns.Add(reader.GetString(1));
        return existingColumns;
    }

    /// <summary>Opens a connection without pooling, so the file is released as soon as the connection is disposed.</summary>
    internal static SQLiteConnection OpenConnection(string databasePath, bool readOnly = false)
    {
        var builder = new SQLiteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false
        };
        if (readOnly)
            builder.ReadOnly = true;

        var connection = new SQLiteConnection(builder.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
