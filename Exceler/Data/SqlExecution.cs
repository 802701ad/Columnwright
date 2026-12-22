using System.Data.SQLite;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Exceler;

/// <summary>A statement failed or did something that isn't allowed. Nothing has been changed.</summary>
internal sealed class SqlExecutionException : Exception
{
    public SqlExecutionException(string message) : base(message) { }
}

/// <summary>What running the statements would do.</summary>
/// <param name="Tables">Every table, in order: a new model for each changed table, the original for the rest.</param>
/// <param name="ChangedTables">The names of the tables whose model is new.</param>
/// <param name="Summary">One line per step and per changed table.</param>
internal sealed record SqlExecutionResult(
    IReadOnlyList<TableEntry> Tables, IReadOnlyList<string> ChangedTables, IReadOnlyList<string> Summary);

/// <summary>
/// Runs the statements that SQL(...) cells are waiting to run.
/// <para>
/// Statements never touch a file. They run against a temporary in-memory database holding what the sheets
/// <em>show</em> (formulas already calculated), and the rows they change are copied into copies of the sheets. Steps run
/// from the lowest number up, and formulas are recalculated between them, so a step sees the effects of the ones before
/// it, including which statements there now are. The caller decides whether to keep the result.
/// </para>
/// </summary>
internal static class SqlExecution
{
    private const int MaxSteps = 1000;
    private static readonly Regex PlainNumber = new(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?$", RegexOptions.CultureInvariant);

    public static bool HasStatements(IReadOnlyList<TableEntry> tables) =>
        tables.Any(t => t.Model.PendingSql().Any());

    /// <summary>
    /// Runs every step. The given tables are only given missing row IDs (rows are told apart by them, and a statement may
    /// copy one); everything else happens to copies. Throws <see cref="SqlExecutionException"/> if anything goes wrong.
    /// </summary>
    public static SqlExecutionResult Run(IReadOnlyList<TableEntry> tables)
    {
        foreach (var table in tables)
            if (table.Model.ColumnCount > 0) RowIds.Ensure(table.Model);

        var copies = tables.Select(t => new TableEntry(t.Name, t.Model.Clone())).ToList();
        new TableLinks().SetTables(copies.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(copies);

        using var database = new WorkingDatabase(copies);
        var summary = new List<string>();
        int lastStep = -1;

        for (int count = 0; ; count++)
        {
            var waiting = copies
                .SelectMany(t => t.Model.PendingSql())
                .Where(s => s.Step > lastStep)
                .ToList();
            if (waiting.Count == 0) break;
            if (count == MaxSteps) throw new SqlExecutionException($"Stopped after {MaxSteps} steps.");

            // Everything for this step, parameters included, was decided before any of it runs.
            int step = waiting.Min(s => s.Step);
            var statements = waiting.Where(s => s.Step == step).ToList();
            foreach (var statement in statements)
                database.Execute(statement);

            summary.Add($"Step {step}: {Count(statements.Count, "statement")}");
            lastStep = step;

            FunctionLibrary.Apply(copies); // a statement may have changed the library
            database.PushFormulaResults();
        }

        var result = tables.ToList();
        var changed = new List<string>();
        for (int i = 0; i < tables.Count; i++)
        {
            if (database.Describe(i) is not { } description) continue;
            result[i] = copies[i];
            changed.Add(tables[i].Name);
            summary.Add($"{tables[i].Name}: {description}");
        }
        return new SqlExecutionResult(result, changed, summary);
    }

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n:N0} {noun}s";

    /// <summary>One table of the temporary database and how its rows correspond to the sheet's.</summary>
    private sealed class Mirror
    {
        public required string Name;
        public required GridModel Model;
        public string Quoted = string.Empty;
        public string[] Types = Array.Empty<string>();
        public string SelectRow = string.Empty;
        public readonly List<long> RowIds = new();                     // the database rowid of each sheet row
        public readonly Dictionary<long, int> Rows = new();            // and the other way round
        public readonly Dictionary<long, string[]> Known = new();      // each row as last read from the database
        public readonly Dictionary<(long, int), string> Pushed = new(); // formula results already written
        public readonly HashSet<long> Updated = new();
        public int Inserted, Deleted;

        public void Reindex()
        {
            Rows.Clear();
            for (int r = 0; r < RowIds.Count; r++) Rows[RowIds[r]] = r;
        }
    }

    private sealed class WorkingDatabase : IDisposable
    {
        private readonly SQLiteConnection _connection = SqliteTableStore.OpenConnection(":memory:");
        private readonly List<Mirror?> _mirrors = new();
        private readonly List<(Mirror Table, long RowId)> _touched = new();
        private bool _running;       // true while a user's statement runs: only then are changes noted and rules applied
        private string? _refusal;

        public WorkingDatabase(IReadOnlyList<TableEntry> tables)
        {
            try
            {
                using (var transaction = _connection.BeginTransaction())
                {
                    foreach (var (name, model) in tables)
                        _mirrors.Add(model.ColumnCount == 0 ? null : Create(name, model));
                    transaction.Commit();
                }
            }
            catch (SQLiteException ex)
            {
                _connection.Dispose();
                throw new SqlExecutionException($"The sheets could not be prepared for SQL: {ex.Message}");
            }

            _connection.Update += (_, e) =>
            {
                if (!_running) return;
                var mirror = _mirrors.FirstOrDefault(m => m != null && string.Equals(m.Name, e.Table, StringComparison.OrdinalIgnoreCase));
                if (mirror != null) _touched.Add((mirror, e.RowId));
            };
            _connection.Authorize += Authorize;
        }

        /// <summary>A statement may read and change rows, and nothing else.</summary>
        private void Authorize(object sender, AuthorizerEventArgs e)
        {
            if (!_running) return;
            switch (e.ActionCode)
            {
                case SQLiteAuthorizerActionCode.Select:
                case SQLiteAuthorizerActionCode.Read:
                case SQLiteAuthorizerActionCode.Insert:
                case SQLiteAuthorizerActionCode.Delete:
                case SQLiteAuthorizerActionCode.Function:
                case SQLiteAuthorizerActionCode.Recursive:
                    return;
                case SQLiteAuthorizerActionCode.Update when !string.Equals(e.Argument2, "ROWID", StringComparison.OrdinalIgnoreCase):
                    return;
            }
            _refusal = "Only statements that read or change rows are allowed (SELECT, INSERT, UPDATE, DELETE).";
            e.ReturnCode = SQLiteAuthorizerReturnCode.Deny;
        }

        private Mirror Create(string name, GridModel model)
        {
            var mirror = new Mirror { Name = name, Model = model, Quoted = SqliteTableStore.QuoteIdentifier(name) };
            var columns = model.Columns.Select(c => SqliteTableStore.QuoteIdentifier(c.Header)).ToList();
            mirror.Types = Enumerable.Range(0, model.ColumnCount).Select(c => TypeOf(model, c)).ToArray();
            mirror.SelectRow = $"SELECT {string.Join(", ", columns)} FROM {mirror.Quoted} WHERE _rowid_ = @row";

            Run($"CREATE TABLE {mirror.Quoted} ({string.Join(", ", columns.Select((c, i) => $"{c} {mirror.Types[i]}"))})");

            using var insert = _connection.CreateCommand();
            insert.CommandText = $"INSERT INTO {mirror.Quoted} ({string.Join(", ", columns)}) " +
                                 $"VALUES ({string.Join(", ", columns.Select((_, i) => $"@p{i}"))})";
            for (int c = 0; c < columns.Count; c++)
                insert.Parameters.Add(new SQLiteParameter($"@p{c}"));

            for (int r = 0; r < model.RowCount; r++)
            {
                for (int c = 0; c < columns.Count; c++)
                    insert.Parameters[c].Value = ToDatabase(model.GetCell(r, c), mirror.Types[c]);
                insert.ExecuteNonQuery();
                mirror.RowIds.Add(_connection.LastInsertRowId);
            }
            mirror.Reindex();
            for (int r = 0; r < model.RowCount; r++)
                mirror.Known[mirror.RowIds[r]] = Read(mirror, mirror.RowIds[r])!;

            // Without a trigger, "DELETE FROM t" empties a table without reporting the rows it removed.
            Run($"CREATE TEMP TRIGGER {SqliteTableStore.QuoteIdentifier("keep_" + _mirrors.Count)} AFTER DELETE ON {mirror.Quoted} BEGIN SELECT 1; END");
            return mirror;
        }

        /// <summary>
        /// A column whose values are all plain numbers compares as numbers. Anything else, including codes with leading
        /// zeros such as 007, stays text.
        /// </summary>
        private static string TypeOf(GridModel model, int column)
        {
            bool any = false;
            for (int r = 0; r < model.RowCount; r++)
            {
                string value = model.GetCell(r, column);
                if (value.Length == 0) continue;
                if (value.Length > 15 || !PlainNumber.IsMatch(value)) return "TEXT";
                any = true;
            }
            return any ? "NUMERIC" : string.Empty;
        }

        private static object ToDatabase(string value, string type)
        {
            if (type == "TEXT") return value;
            if (value.Length == 0) return DBNull.Value;
            if (value.Length <= 15 && PlainNumber.IsMatch(value))
                return long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole)
                    ? whole
                    : double.Parse(value, CultureInfo.InvariantCulture);
            return value;
        }

        private static string FromDatabase(object value) => value switch
        {
            DBNull => string.Empty,
            double d => d.ToString("G15", CultureInfo.InvariantCulture),
            byte[] bytes => Convert.ToHexString(bytes),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };

        /// <summary>A value written by SQL is always plain text in the sheet, never a new formula.</summary>
        private static string AsLiteral(string value) => value.StartsWith('=') ? "=" + value : value;

        private void Run(string sql)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private string[]? Read(Mirror mirror, long rowId)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = mirror.SelectRow;
            command.Parameters.AddWithValue("@row", rowId);
            using var reader = command.ExecuteReader();
            if (!reader.Read()) return null;
            var values = new string[reader.FieldCount];
            for (int c = 0; c < values.Length; c++)
                values[c] = FromDatabase(reader.GetValue(c));
            return values;
        }

        private void Write(Mirror mirror, long rowId, int column, string value)
        {
            using var command = _connection.CreateCommand();
            string name = SqliteTableStore.QuoteIdentifier(mirror.Model.Columns[column].Header);
            command.CommandText = $"UPDATE {mirror.Quoted} SET {name} = @value WHERE _rowid_ = @row";
            command.Parameters.AddWithValue("@value", ToDatabase(value, mirror.Types[column]));
            command.Parameters.AddWithValue("@row", rowId);
            command.ExecuteNonQuery();
        }

        public void Execute(SqlStatement statement)
        {
            _touched.Clear();
            _refusal = null;
            try
            {
                try
                {
                    _running = true;
                    using var command = _connection.CreateCommand();
                    command.CommandText = statement.Text;
                    foreach (var value in statement.Parameters)
                        command.Parameters.Add(new SQLiteParameter { Value = value ?? DBNull.Value });
                    command.ExecuteNonQuery();
                }
                finally
                {
                    _running = false;
                }

                foreach (var group in _touched.GroupBy(t => t.Table))
                    CopyBack(group.Key, group.Select(t => t.RowId).Distinct().OrderBy(id => id).ToList());
            }
            catch (Exception ex) when (ex is SQLiteException or SqlExecutionException)
            {
                throw new SqlExecutionException($"{_refusal ?? ex.Message}\n\n{statement.Preview}");
            }
        }

        /// <summary>Applies what a statement did to some rows of one table to the sheet.</summary>
        private void CopyBack(Mirror mirror, List<long> rowIds)
        {
            var model = mirror.Model;
            var deleted = new List<int>();
            var inserted = new List<(long RowId, string[] Values)>();

            foreach (long rowId in rowIds)
            {
                var values = Read(mirror, rowId);
                if (!mirror.Rows.TryGetValue(rowId, out int row))
                {
                    if (values != null) inserted.Add((rowId, values));
                    continue;
                }
                if (values == null)
                {
                    deleted.Add(row);
                    continue;
                }

                var before = mirror.Known[rowId];
                for (int c = 0; c < values.Length; c++)
                {
                    if (values[c] == before[c]) continue;
                    if (model.IsFormula(row, c))
                        throw new SqlExecutionException(
                            $"The statement would overwrite a formula: column \"{model.Columns[c].Header}\", row {row + 1} of {mirror.Name}.");
                    model.SetCell(row, c, AsLiteral(values[c]));
                    mirror.Updated.Add(rowId);
                }
                mirror.Known[rowId] = values;
            }

            // Worked out before rows go, so replacing every row of a table still keeps its calculated columns.
            var formulas = inserted.Count == 0 ? null : ColumnFormulas(model);

            foreach (int row in deleted.OrderByDescending(r => r))
            {
                long rowId = mirror.RowIds[row];
                model.RemoveRow(row);
                mirror.RowIds.RemoveAt(row);
                mirror.Known.Remove(rowId);
                mirror.Updated.Remove(rowId);
                mirror.Deleted++;
            }
            if (deleted.Count > 0) mirror.Reindex();

            foreach (var (rowId, values) in inserted)
            {
                var cells = new string[values.Length];
                for (int c = 0; c < values.Length; c++)
                {
                    if (formulas![c] is { } formula)
                    {
                        if (values[c].Length > 0)
                            throw new SqlExecutionException(
                                $"The statement gives a value to \"{model.Columns[c].Header}\" of {mirror.Name}, which is a calculated column.");
                        cells[c] = formula;
                    }
                    else
                    {
                        cells[c] = AsLiteral(values[c]);
                    }
                }

                int id = model.IdColumn;
                if (id >= 0 && string.IsNullOrWhiteSpace(cells[id]))
                {
                    cells[id] = RowIds.NewId();
                    Write(mirror, rowId, id, cells[id]);
                }

                mirror.Rows[rowId] = model.AddRow(cells);
                mirror.RowIds.Add(rowId);
                mirror.Known[rowId] = Read(mirror, rowId)!;
                mirror.Inserted++;
            }
        }

        /// <summary>For each column, the formula a new row should get: the one every filled cell of the column holds, if they agree.</summary>
        private static string?[] ColumnFormulas(GridModel model)
        {
            var result = new string?[model.ColumnCount];
            for (int c = 0; c < model.ColumnCount; c++)
            {
                if (model.GetFormulaCount(c) == 0) continue;
                string? shared = null;
                for (int r = 0; r < model.RowCount; r++)
                {
                    string source = model.GetSource(r, c);
                    if (source.Length == 0) continue;
                    shared ??= source;
                    if (source != shared || !FormulaSyntax.IsFormula(source)) { shared = null; break; }
                }
                result[c] = shared;
            }
            return result;
        }

        /// <summary>Puts the recalculated results of formula cells into the database, for the next step to read.</summary>
        public void PushFormulaResults()
        {
            foreach (var mirror in _mirrors)
            {
                if (mirror == null) continue;
                for (int r = 0; r < mirror.Model.RowCount; r++)
                {
                    long rowId = mirror.RowIds[r];
                    bool wrote = false;
                    for (int c = 0; c < mirror.Model.ColumnCount; c++)
                    {
                        if (!mirror.Model.IsFormula(r, c)) continue;
                        string value = mirror.Model.GetCell(r, c);
                        if (mirror.Pushed.TryGetValue((rowId, c), out var last) && last == value) continue;
                        Write(mirror, rowId, c, value);
                        mirror.Pushed[(rowId, c)] = value;
                        wrote = true;
                    }
                    if (wrote) mirror.Known[rowId] = Read(mirror, rowId)!;
                }
            }
        }

        /// <summary>What happened to a table, or null if nothing did.</summary>
        public string? Describe(int table)
        {
            if (_mirrors[table] is not { } mirror) return null;
            var parts = new List<string>();
            int updated = mirror.Updated.Count;
            if (updated > 0) parts.Add($"{Count(updated, "row")} updated");
            if (mirror.Inserted > 0) parts.Add($"{Count(mirror.Inserted, "row")} added");
            if (mirror.Deleted > 0) parts.Add($"{Count(mirror.Deleted, "row")} deleted");
            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        public void Dispose() => _connection.Dispose();
    }
}
