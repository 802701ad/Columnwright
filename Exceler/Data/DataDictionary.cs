using System.Data.SQLite;
using System.Globalization;
using System.Text;

namespace Exceler;

/// <summary>
/// A database's tables and columns as SQL comments, for an AI assistant that is to write a query: pasted by the user, or
/// sent by <see cref="SqlAssistant"/>.
/// </summary>
internal static class DataDictionary
{
    private const int SampleValueCount = 3;
    private const int SampleValueMaxLength = 40;

    private sealed record ColumnInfo(string Name, string Type, bool NotNull, bool PrimaryKey);

    /// <summary>With <paramref name="includeSamples"/>, each column also shows a few of the values in it.</summary>
    public static string Build(SQLiteConnection connection, bool includeSamples)
    {
        var objects = new List<(string Name, string Type)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                @"SELECT name, type FROM sqlite_master
                  WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite\_%' ESCAPE '\'
                  ORDER BY name;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                objects.Add((reader.GetString(0), reader.GetString(1)));
        }

        var text = new StringBuilder();
        text.AppendLine("-- DATA DICTIONARY for a SQLite database.");
        text.AppendLine("-- To get a query from an LLM: paste this whole block, fill in the QUESTION line, and ask for one SQLite query (SQL only).");
        text.Append("-- Rules: use only the tables and columns listed here; double-quote every identifier");
        text.AppendLine(includeSamples ? "; values after 'e.g.' are samples, not a full list." : ".");
        text.AppendLine("--");

        foreach (var (name, type) in objects)
        {
            var columns = ReadColumns(connection, name);
            if (columns.Count == 0) continue;

            text.AppendLine($"-- {type.ToUpperInvariant()} {Quote(name)} ({CountRows(connection, name):N0} rows)");

            int nameWidth = columns.Max(c => Quote(c.Name).Length);
            int typeWidth = columns.Max(c => DisplayType(c).Length);
            foreach (var column in columns)
            {
                var notes = new List<string>();
                if (column.PrimaryKey) notes.Add("primary key");
                if (column.NotNull) notes.Add("not null");

                string line = $"--   {Quote(column.Name).PadRight(nameWidth)}  {DisplayType(column).PadRight(typeWidth)}";
                if (notes.Count > 0)
                    line += "  " + string.Join(", ", notes);

                if (includeSamples)
                {
                    var samples = ReadSamples(connection, name, column.Name);
                    if (samples.Count > 0)
                        line += "  e.g. " + string.Join(", ", samples);
                }

                text.AppendLine(line.TrimEnd());
            }

            foreach (string foreignKey in ReadForeignKeys(connection, name))
                text.AppendLine($"--   foreign key: {foreignKey}");

            text.AppendLine("--");
        }

        return text.ToString();
    }

    private static List<ColumnInfo> ReadColumns(SQLiteConnection connection, string table)
    {
        var columns = new List<ColumnInfo>();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({Quote(table)});";
        using var reader = command.ExecuteReader();
        int nameOrdinal = reader.GetOrdinal("name");
        int typeOrdinal = reader.GetOrdinal("type");
        int notNullOrdinal = reader.GetOrdinal("notnull");
        int pkOrdinal = reader.GetOrdinal("pk");
        while (reader.Read())
        {
            columns.Add(new ColumnInfo(
                reader.GetString(nameOrdinal),
                reader.IsDBNull(typeOrdinal) ? "" : reader.GetString(typeOrdinal),
                reader.GetInt32(notNullOrdinal) != 0,
                reader.GetInt32(pkOrdinal) > 0));
        }
        return columns;
    }

    private static List<string> ReadForeignKeys(SQLiteConnection connection, string table)
    {
        var keys = new List<string>();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA foreign_key_list({Quote(table)});";
        using var reader = command.ExecuteReader();
        int targetTable = reader.GetOrdinal("table");
        int fromColumn = reader.GetOrdinal("from");
        int toColumn = reader.GetOrdinal("to");
        while (reader.Read())
        {
            string reference = Quote(reader.GetString(targetTable));
            if (!reader.IsDBNull(toColumn))
                reference += "." + Quote(reader.GetString(toColumn));
            keys.Add($"{Quote(reader.GetString(fromColumn))} -> {reference}");
        }
        return keys;
    }

    private static long CountRows(SQLiteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {Quote(table)};";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static List<string> ReadSamples(SQLiteConnection connection, string table, string column)
    {
        var samples = new List<string>();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT DISTINCT {Quote(column)} FROM {Quote(table)} WHERE {Quote(column)} IS NOT NULL LIMIT {SampleValueCount};";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            samples.Add(FormatSample(reader.GetValue(0)));
        return samples;
    }

    private static string FormatSample(object value)
    {
        switch (value)
        {
            case string s:
                s = s.Replace('\r', ' ').Replace('\n', ' ');
                if (s.Length > SampleValueMaxLength)
                    s = s[..SampleValueMaxLength] + "...";
                return "'" + s.Replace("'", "''") + "'";
            case byte[]:
                return "<blob>";
            default:
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
    }

    private static string DisplayType(ColumnInfo column) =>
        string.IsNullOrWhiteSpace(column.Type) ? "ANY" : column.Type.ToUpperInvariant();

    private static string Quote(string identifier) =>
        "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
