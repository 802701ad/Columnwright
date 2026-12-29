using System.Data.SQLite;

namespace Columnwright;

internal static class ReportTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        var parts = Reports.Split("-- One\nSELECT ';' AS [a;b]; -- trailing\n/* ; */\n-- Two\nSELECT \"x;y\";\n-- only a comment\n");
        check("reports: statements", parts.Count, 2);
        check("reports: titles", string.Join(",", parts.Select(p => p.Title)), "One,Two");
        check("reports: without dictionary", Reports.WithoutDictionary("-- x\n" + Reports.StarterMarker + "\nSELECT 1;"), "SELECT 1;");

        const string trigger = "CREATE TEMP TRIGGER t AFTER INSERT ON a BEGIN SELECT CASE WHEN 1 THEN 2 END; DELETE FROM b; END";
        check("reports: a trigger is one statement", string.Join("|", Reports.Split(trigger + "; SELECT 1").Select(p => p.Sql)), trigger + ";|SELECT 1");

        var samples = SampleTables.Create();
        var saved = Reports.Read(samples);
        check("reports: samples", saved.Count, 2);
        foreach (var report in saved)
        {
            using var data = SqliteTableStore.CreateSavedSnapshot(null, samples);
            var run = Reports.Run(data, report.Sql);
            check($"reports: {report.Name} runs", run.Error, null);
            check($"reports: {report.Name} results", run.Results.Count, 2);
            check($"reports: {report.Name} has rows", run.Results.All(r => r.Data.Rows.Count > 0), true);
        }

        var model = new GridModel();
        foreach (var column in new[] { "Code", "Qty", "Price", "Total" }) model.AddColumn(column);
        model.AddRow("007", "9", "0.1", "=Qty * Price");
        model.AddRow("010", "10", "0.2", "=Qty * Price");
        var tables = new List<TableEntry> { new("T", model) };

        using (var data = SqliteTableStore.CreateSavedSnapshot(null, tables))
        {
            var run = Reports.Run(data, "SELECT Code, Qty FROM T ORDER BY Qty; SELECT SUM(Price) AS s FROM T");
            check("reports: numbers sort as numbers", run.Results[0].Data.Rows[0]["Code"], "007");
            check("reports: 15 digits", Reports.ToCsv(run.Results[1].Data), "s\r\n0.3\r\n");

            run = Reports.Run(data, "SELECT 1;\n-- Bad\nSELECT nothing FROM T; SELECT 2");
            check("reports: stops at an error", run.Results.Count, 1);
            check("reports: names the failing statement", run.Error!.StartsWith("Bad: "), true);

            string other = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db");
            check("reports: no ATTACH", Reports.Run(data, $"ATTACH '{other}' AS o").Error != null, true);
            check("reports: no VACUUM INTO", Reports.Run(data, $"VACUUM INTO '{other}'").Error != null, true);
            check("reports: nothing written", File.Exists(other), false);

            var page = Reports.ToHtml(new SavedReport("<R&D>", "", ""), Reports.Run(data, "SELECT '<b>' AS x"), DateTime.Now);
            check("reports: html is escaped", page.Contains("&lt;b&gt;") && page.Contains("&lt;R&amp;D&gt;"), true);
        }

        var store = Reports.CreateTable();
        store.AddRow();
        Reports.Store(store, "A", "SELECT 1");
        Reports.Store(store, "a", "SELECT 2");
        Reports.Store(store, "B", "SELECT 3");
        check("reports: saved rows", store.RowCount, 2);
        check("reports: replaced by name", Reports.Read(new[] { new TableEntry("reports", store) })[0].Sql, "SELECT 2");

        var first = Reports.Read(new[] { new TableEntry("Reports", store) })[0];
        check("reports: other SQL", Reports.Replace(store, first, "SELECT 4") && store.GetCell(first.Row, 2) == "SELECT 4", true);
        store.SetCell(first.Row, 2, "=\"SELECT \" & 5");
        first = Reports.Read(new[] { new TableEntry("Reports", store) })[0];
        check("reports: a formula is not lost", Reports.Replace(store, first, "SELECT 6"), false);

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            ValueDatabase.Export(path, tables);
            check("export: no errors, and replaces an earlier export", ValueDatabase.Export(path, tables), 0);
            using var file = SqliteTableStore.OpenConnection(path, readOnly: true);
            using var command = file.CreateCommand();
            command.CommandText = "SELECT group_concat(type) FROM pragma_table_info('T')";
            check("export: column types", command.ExecuteScalar(), "TEXT,INTEGER,REAL,REAL");
            command.CommandText = "SELECT SUM(Total) > 2.8 FROM T";
            check("export: formula results", Convert.ToInt64(command.ExecuteScalar()), 1L);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
