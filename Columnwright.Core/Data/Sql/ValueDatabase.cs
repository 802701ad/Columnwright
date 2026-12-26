using System.Data.SQLite;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>
/// Writes what the tables <em>show</em> (formulas already calculated) into a database, with numbers stored as numbers.
/// The one place that does this, so that <c>SQL()</c>, Query with SQL, reports and the reporting export all see the same data.
/// </summary>
internal static class ValueDatabase
{
    private static readonly Regex PlainNumber = new(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?$", RegexOptions.CultureInvariant);

    /// <summary>Creates (replacing any of the same name) one table per sheet.</summary>
    public static void Fill(SQLiteConnection connection, IReadOnlyList<TableEntry> tables)
    {
        using var transaction = connection.BeginTransaction();
        foreach (var (name, model) in tables)
            if (model.ColumnCount > 0)
                Create(connection, transaction, name, model);
        transaction.Commit();
    }

    /// <summary>
    /// Writes a new database file of calculated values for other programs (such as a report writer) to read. The file is
    /// written beside the target and then moved over it, so a failure leaves any earlier export as it was.
    /// </summary>
    /// <returns>The number of exported cells that show an error.</returns>
    public static int Export(string path, IReadOnlyList<TableEntry> tables)
    {
        string fullPath = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(fullPath)!, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var connection = SqliteTableStore.OpenConnection(temporary))
                Fill(connection, tables);
            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }

        int errors = 0;
        foreach (var (_, model) in tables)
            for (int r = 0; r < model.RowCount; r++)
                for (int c = 0; c < model.ColumnCount; c++)
                    if (model.GetCellError(r, c) != null)
                        errors++;
        return errors;
    }

    private static void Create(SQLiteConnection connection, SQLiteTransaction transaction, string tableName, GridModel model)
    {
        string table = SqliteTableStore.QuoteIdentifier(tableName);
        var columns = model.Columns.Select(c => SqliteTableStore.QuoteIdentifier(c.Header)).ToList();

        var values = new string[model.RowCount, columns.Count];
        for (int r = 0; r < model.RowCount; r++)
            for (int c = 0; c < columns.Count; c++)
            {
                string value = model.GetCell(r, c);
                // a query still waiting has no value yet
                values[r, c] = value == FormulaErrors.SqlWaiting && model.IsFormula(r, c) ? string.Empty : value;
            }
        var types = Enumerable.Range(0, columns.Count).Select(c => TypeOf(values, c)).ToArray();

        using (var create = connection.CreateCommand())
        {
            create.Transaction = transaction;
            create.CommandText = $"DROP TABLE IF EXISTS {table}; " +
                                 $"CREATE TABLE {table} ({string.Join(", ", columns.Select((c, i) => $"{c} {types[i]}"))})";
            create.ExecuteNonQuery();
        }

        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = $"INSERT INTO {table} ({string.Join(", ", columns)}) " +
                             $"VALUES ({string.Join(", ", columns.Select((_, i) => $"@p{i}"))})";
        for (int c = 0; c < columns.Count; c++)
            insert.Parameters.Add(new SQLiteParameter($"@p{c}"));

        for (int r = 0; r < model.RowCount; r++)
        {
            for (int c = 0; c < columns.Count; c++)
                insert.Parameters[c].Value = ToDatabase(values[r, c], types[c]);
            insert.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// A column whose values are all plain numbers compares as numbers: INTEGER if they are all whole, else REAL. Anything
    /// else, including codes with leading zeros such as 007, is TEXT.
    /// </summary>
    private static string TypeOf(string[,] values, int column)
    {
        bool any = false, fraction = false;
        for (int r = 0; r < values.GetLength(0); r++)
        {
            string value = values[r, column];
            if (value.Length == 0) continue;
            if (value.Length > 15 || !PlainNumber.IsMatch(value)) return "TEXT";
            any = true;
            fraction |= value.Contains('.');
        }
        return !any ? "TEXT" : fraction ? "REAL" : "INTEGER";
    }

    private static object ToDatabase(string value, string type)
    {
        if (type == "TEXT") return value;
        if (value.Length == 0) return DBNull.Value;
        return type == "INTEGER"
            ? long.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
            : double.Parse(value, CultureInfo.InvariantCulture);
    }
}
