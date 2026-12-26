using System.Data.SQLite;
using System.Globalization;

namespace Columnwright;

/// <summary>How many queries were run, and how many of them gave an error.</summary>
internal sealed record SqlExecutionResult(int Queries, int Failed, bool Unfinished)
{
    public string Describe()
    {
        string text = Queries == 1 ? "Ran 1 query" : $"Ran {Queries:N0} queries";
        if (Failed > 0) text += $"; {Failed:N0} failed (select a {FormulaErrors.SqlFailed} cell to see why)";
        if (Unfinished) text += "; stopped because queries kept producing new queries";
        return text + ".";
    }
}

/// <summary>
/// Runs the queries of the SQL() formulas. Like any formula they only show: nothing is written to a table or a file.
/// <para>
/// Queries run against a temporary in-memory database holding what the sheets <em>show</em>, formulas already
/// calculated. Steps run from the lowest number up, and formulas are recalculated between them, so a step can read
/// what earlier steps answered. A query whose values come from another query waits for that answer.
/// </para>
/// </summary>
internal static class SqlExecution
{
    private const int MaxRounds = 100;

    public static SqlExecutionResult Run(IReadOnlyList<TableEntry> tables)
    {
        if (tables.Count == 0) return new SqlExecutionResult(0, 0, false);

        var links = tables[0].Model.Links;
        links.SetTables(tables.Select(t => t.Model).ToList()); // does nothing when they already see each other
        var results = links.Sql;
        results.Clear();

        int queries = 0, failed = 0;
        bool unfinished = false;
        for (int round = 0; ; round++)
        {
            results.Waiting.Clear();
            foreach (var table in tables)
                table.Model.CalculateAll();
            if (results.Waiting.Count == 0) break;
            if (round == MaxRounds) { unfinished = true; break; }

            int step = results.Waiting.Values.Min(s => s.Step);
            var statements = results.Waiting.Values.Where(s => s.Step == step).ToList();

            using var database = new WorkingDatabase(tables);
            foreach (var statement in statements)
            {
                var answer = database.Ask(statement);
                results.Answer(statement, answer);
                queries++;
                if (answer.IsError) failed++;
            }
        }

        foreach (var table in tables)
            table.Model.ForgetResults();
        return new SqlExecutionResult(queries, failed, unfinished);
    }

    /// <summary>A copy of what the tables show, which queries may read and nothing else.</summary>
    private sealed class WorkingDatabase : IDisposable
    {
        private readonly SQLiteConnection _connection = SqliteTableStore.OpenConnection(":memory:");
        private bool _refused;

        public WorkingDatabase(IReadOnlyList<TableEntry> tables)
        {
            try
            {
                ValueDatabase.Fill(_connection, tables);
            }
            catch
            {
                _connection.Dispose();
                throw;
            }

            _connection.Authorize += (_, e) =>
            {
                if (e.ActionCode is SQLiteAuthorizerActionCode.Select or SQLiteAuthorizerActionCode.Read
                    or SQLiteAuthorizerActionCode.Function or SQLiteAuthorizerActionCode.Recursive) return;
                _refused = true;
                e.ReturnCode = SQLiteAuthorizerReturnCode.Deny;
            };
        }

        /// <summary>The one value a query gives (blank if it finds nothing), or an error saying what is wrong.</summary>
        public FormulaValue Ask(SqlStatement statement)
        {
            static FormulaValue Failed(string why, SqlStatement statement) =>
                FormulaValue.Error(FormulaErrors.SqlFailed, $"{why}. {statement.Preview}");

            _refused = false;
            try
            {
                using var command = _connection.CreateCommand();
                command.CommandText = statement.Text;
                foreach (var value in statement.Parameters)
                    command.Parameters.Add(new SQLiteParameter { Value = value ?? DBNull.Value });

                using var reader = command.ExecuteReader();
                if (reader.FieldCount != 1)
                    return Failed("A query must give one column", statement);
                if (!reader.Read()) return default;
                object first = reader.GetValue(0);
                if (reader.Read())
                    return Failed("The query gave more than one row; total it or add LIMIT 1", statement);

                return first switch
                {
                    DBNull => default,
                    long or int or double or float or decimal =>
                        FormulaValue.FromNumber(Convert.ToDouble(first, CultureInfo.InvariantCulture)),
                    byte[] bytes => FormulaValue.FromText(Convert.ToHexString(bytes)),
                    _ => FormulaValue.FromText(Convert.ToString(first, CultureInfo.InvariantCulture) ?? string.Empty)
                };
            }
            catch (SQLiteException ex)
            {
                return Failed(_refused ? "SQL() can only ask questions: use SELECT" : ex.Message.ReplaceLineEndings(" "), statement);
            }
        }

        public void Dispose() => _connection.Dispose();
    }
}