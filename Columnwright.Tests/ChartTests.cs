namespace Columnwright;

internal static class ChartTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        var model = new GridModel();
        foreach (var column in new[] { "Date", "Region", "Qty", "Price", "Amount", "ID" }) model.AddColumn(column);
        model.AddRow("2025-01-05", "East", "1", "10", "=Qty * Price", "a");
        model.AddRow("2025-01-20", "West", "2", "10", "=Qty * Price", "b");
        model.AddRow("2025-03-02", "East", "3", "10", "=Qty * Price", "c");
        model.AddRow("2025-03-09", "East", "n/a", "10", "=Qty * Price", "d");
        model.AddRow("", "", "", "", "", "e"); // an unused row

        var chart = new ChartDefinition { X = "Region", Y = new[] { "Amount" } };
        ChartData Draw(ChartDefinition c) => model.BuildChart("t", c);
        static string Values(ChartData d) => string.Join(" | ", d.Series.Select(s =>
            s.Name + ": " + string.Join(",", s.Values.Select(v => v?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"))));
        static string Labels(ChartData d) => string.Join(",", d.Categories.Select(c => c.Label));

        var data = Draw(chart);
        check("chart: totals, largest first", $"{Labels(data)} {Values(data)}", "East,West Amount: 40,20");
        check("chart: says what was left out", data.Subtitle, "1 value(s) that aren't numbers left out");
        check("chart: rows behind a bar", string.Join(",", data.Series[0].Rows[0]), "0,2");

        data = Draw(chart with { Where = "Region = \"East\" AND Qty <> \"n/a\"" });
        check("chart: where", $"{Labels(data)} {Values(data)}", "East Amount: 40");
        model.AddRow("2025-03-10", "East", "1", "10", "=Qty * Price", "f");
        check("chart: a row added later is in it", Values(Draw(chart with { Where = "Region = \"East\"" })), "Amount: 50");
        model.RemoveRow(model.RowCount - 1);

        check("chart: unknown name in where", Draw(chart with { Where = "Nothing > 1" }).Problem?.StartsWith("Where: "), true);
        check("chart: unknown column", Draw(chart with { X = "Town" }).Problem, "There is no column called Town.");

        data = Draw(chart with { X = "Date", Dates = "month" });
        check("chart: months, with the empty one", $"{Labels(data)} {Values(data)}", "Jan 2025,Feb 2025,Mar 2025 Amount: 30,-,30");
        data = Draw(chart with { X = "Date" });
        check("chart: few dates stay days", data.Categories.Count, 4);

        data = Draw(chart with { Y = Array.Empty<string>(), Total = "count" });
        check("chart: counting rows", Values(data), "Rows: 3,1");
        data = Draw(chart with { Total = "average" });
        check("chart: average", Values(data), "Amount: 20,20");

        data = Draw(chart with { X = "Date", Dates = "month", Split = "Region", Stacked = true });
        check("chart: split", Values(data), "East: 10,-,30 | West: 20,-,-");
        check("chart: split with two values", Draw(chart with { Split = "Region", Y = new[] { "Qty", "Amount" } }).Problem != null, true);

        data = Draw(new ChartDefinition { Type = "scatter", X = "Qty", Y = new[] { "Amount" } });
        check("chart: scatter needs numbers", data.Problem != null, true);
        data = Draw(new ChartDefinition { Type = "scatter", X = "Qty", Y = new[] { "Amount" }, Where = "Qty <> \"n/a\"" });
        check("chart: scatter points", data.Points.Count, 3);

        // drawing
        var shapes = ChartLayout.Build(Draw(chart), 600, 400);
        check("chart: a bar each", shapes.OfType<ChartRect>().Count(r => r.Hit != null), 2);
        check("chart: shapes inside", shapes.OfType<ChartRect>().All(r => r.X >= 0 && r.Y >= 0 && r.X + r.Width <= 600 && r.Y + r.Height <= 400), true);
        check("chart: bar chart", ChartLayout.Build(Draw(chart with { Type = "bar" }), 600, 400).OfType<ChartRect>().Count(), 2);
        check("chart: line chart", ChartLayout.Build(Draw(chart with { Type = "line", X = "Date" }), 600, 400).OfType<ChartDot>().Count(), 3);
        check("chart: round ticks", ChartLayout.Scale(0, 93), (0.0, 100.0, 20.0));
        check("chart: svg", ChartSvg.Build(Draw(chart) with { Title = "A<B" }).Contains("A&lt;B"), true);

        // suggesting one
        var suggested = model.SuggestChart(new[] { 4 });
        check("chart: suggested against the date", $"{suggested.Type} {suggested.X} {string.Join("+", suggested.Y)}", "column Date Amount");
        check("chart: two numbers make a scatter", model.SuggestChart(new[] { 3, 4 }).Type, "scatter");
        suggested = model.SuggestChart(new[] { 1 });
        check("chart: names alone are counted", $"{suggested.X} {suggested.Total} {suggested.Y.Count}", "Region count 0");

        // text and file
        var full = new ChartDefinition
        {
            Type = "bar", X = "Region", Y = new[] { "Amount" }, Split = "Date", Total = "average", Stacked = true,
            Dates = "year", Where = "Region <> \"it's\""
        };
        model.SetChartDefinitions(new[] { KeyValuePair.Create("By region", full), KeyValuePair.Create("Plain", chart) });
        string text = GridTomlSerializer.Serialize(model);
        var read = GridTomlSerializer.Deserialize(text);
        check("chart: text round trip", read.ChartDefinitions.SequenceEqual(model.ChartDefinitions), true);
        check("chart: copied with the table", model.Clone().ChartDefinitions.SequenceEqual(model.ChartDefinitions), true);
        check("chart: a wrong setting is reported",
            Fails("[charts]\na = { x = \"A\", wher = \"1\" }\n[[rows]]\nA = \"1\""), true);
        check("chart: a wrong type is reported", Fails("[charts]\na = { type = \"pie\", x = \"A\" }\n[[rows]]\nA = \"1\""), true);

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".clrs");
        try
        {
            SqliteTableStore.Save(path, new[] { new TableEntry("T", model) }, overwriteTarget: true);
            var loaded = SqliteTableStore.Load(path)[0].Model;
            check("chart: saved in the file", loaded.ChartDefinitions.SequenceEqual(model.ChartDefinitions), true);
        }
        finally
        {
            File.Delete(path);
        }

        // renaming
        model.SetChartDefinitions(new[] { KeyValuePair.Create("c", full with { Where = "Qty > 1" }) });
        check("chart: counted before a column is deleted", model.CountUsesOf(2).Charts, 1);
        model.RenameColumn(2, "Count");
        model.RenameColumn(1, "Area");
        model.RenameColumn(4, "Total");
        var renamed = model.ChartDefinitions[0].Value;
        check("chart: follows renames", $"{renamed.X} {renamed.Y[0]} {renamed.Where}", "Area Total Count > 1");

        // the order of names along the bottom
        string Ordered(string order) => Labels(Draw(new ChartDefinition { X = "Area", Y = new[] { "Total" }, Order = order }));
        check("chart: largest first by itself", $"{Ordered("")} {Draw(new ChartDefinition { X = "Area" }).Order}", "East,West largest");
        check("chart: smallest first", Ordered("smallest"), "West,East");
        check("chart: by name", Ordered("name"), "East,West");
        check("chart: as in the table", Ordered("table"), "East,West");
        check("chart: no order for dates", Draw(new ChartDefinition { X = "Date" }).Order, null);
        var smallest = new ChartDefinition { X = "Area", Order = "smallest" };
        model.SetChartDefinitions(new[] { KeyValuePair.Create("o", smallest) });
        check("chart: order in the text", GridTomlSerializer.Deserialize(GridTomlSerializer.Serialize(model)).ChartDefinitions[0].Value, smallest);
        model.SetChartDefinitions(new[] { KeyValuePair.Create("c", renamed) });

        // ticked values: the grid's filter to begin with, then the chart's own
        model.View.Filter(1, new[] { "East" });
        var ticked = new ChartDefinition { X = "Area", Y = new[] { "Total" }, Only = model.FiltersFromGrid() };
        model.View.Clear();
        check("chart: filter from the grid", $"{ticked.Only[0].Column} {string.Join(",", ticked.Only[0].Values)}", "Area East");
        check("chart: keeps the ticked values", Values(Draw(ticked)), "Total: 40");
        check("chart: says how it is filtered", Draw(ticked).Subtitle.Contains("Area: East"), true);
        check("chart: what is ticked",
            string.Join(",", model.ChartFilterChoices(ticked, 1).Select(v => $"{v.Shown}={v.Kept}")), "East=True,West=False");
        check("chart: tick another", Values(Draw(model.FilterChart(ticked, 1, new[] { "West" }))), "Total: 20");
        check("chart: tick them all", model.FilterChart(ticked, 1, null).Only.Count, 0);
        model.SetChartDefinitions(new[] { KeyValuePair.Create("t", ticked) });
        check("chart: filter in the text", GridTomlSerializer.Deserialize(GridTomlSerializer.Serialize(model)).ChartDefinitions[0].Value, ticked);
        model.RenameColumn(1, "Zone");
        check("chart: filter follows a rename", model.ChartDefinitions[0].Value.Only[0].Column, "Zone");
        model.RenameColumn(1, "Area");
        model.SetChartDefinitions(new[] { KeyValuePair.Create("c", renamed) });

        // reports
        var tables = new List<TableEntry> { new("T", model) };
        using var snapshot = SqliteTableStore.CreateSavedSnapshot(null, tables);
        var run = Reports.Run(snapshot, "-- By area\n-- chart: bar\nSELECT Area, SUM(Total) AS Total FROM T WHERE Area <> '' GROUP BY Area ORDER BY Area DESC");
        check("chart: report title", run.Results[0].Title, "By area");
        var drawn = run.Results[0].Chart!;
        check("chart: report keeps the query's order", $"{drawn.Type} {Labels(drawn)} {Values(drawn)}", "bar West,East Total: 20,40");
        check("chart: in the page", Reports.ToHtml(new SavedReport("r", "", ""), run, DateTime.Now).Contains("<svg"), true);

        run = Reports.Run(snapshot, "-- chart: line stacked x=Date y=\"Count\" split=Area\nSELECT Area, Date, Count FROM T WHERE Area <> ''");
        drawn = run.Results[0].Chart!;
        check("chart: report settings", $"{drawn.Type} {drawn.Axis} {drawn.Series.Count}", "line Date 2");
        run = Reports.Run(snapshot, "-- chart: pie\nSELECT 1");
        check("chart: report mistake is said", run.Results[0].Chart!.Problem?.Contains("pie"), true);
        check("chart: none unless asked", Reports.Run(snapshot, "SELECT 1").Results[0].Chart, null);

        // chart lines, written and put in a script
        var odd = new ChartDefinition { Type = "bar", Stacked = true, X = "Unit price", Y = new[] { "a \"b\"", "c,d", "Qty" }, Total = "average" };
        string written = ReportCharts.Write(odd);
        check("chart line: written", written, "bar stacked x=\"Unit price\" y=\"a \"\"b\"\"\",\"c,d\",Qty total=average");
        check("chart line: read back", ReportCharts.Parse(written).Chart, odd);
        check("chart line: an empty name is no name", ReportCharts.Parse("line y=\"\"").Problem != null, true);

        const string two = "-- One\r\nSELECT 1;\r\n\r\n-- Two\r\n  SELECT 2;";
        string both = ReportCharts.Put(ReportCharts.Put(two, 1, "line"), 0, "bar");
        check("chart line: added", both, "-- One\r\n-- chart: bar\r\nSELECT 1;\r\n\r\n-- Two\r\n-- chart: line\r\n  SELECT 2;");
        check("chart line: replaced", ReportCharts.Put(both, 1, "column"), both.Replace("line", "column"));
        check("chart line: taken out", ReportCharts.Put(ReportCharts.Put(both, 0, null), 1, null), two);
        check("chart line: keeps the titles", string.Join(",", Reports.Split(both).Select(s => s.Title)), "One,Two");
        check("chart line: bare", ReportCharts.Put("SELECT 1", 0, "bar"), "-- chart: bar\r\nSELECT 1");
        check("chart line: after another on its line", ReportCharts.Put("SELECT 1; SELECT 2", 1, "bar"), "SELECT 1; \r\n-- chart: bar\r\nSELECT 2");
        check("chart line: after a remark on that line", ReportCharts.Put("SELECT 1; -- one\nSELECT 2", 1, "bar"), "SELECT 1; -- one\n-- chart: bar\nSELECT 2");
        foreach (string script in new[] { both, "SELECT 1; SELECT 2", "SELECT 1; -- one\nSELECT 2", "SELECT 1; -- chart: bar\nSELECT 2" })
            check($"chart line: found again in {script}", ReportCharts.LineOf(Reports.Split(ReportCharts.Put(script, 1, "scatter x=a"))[1].Sql), "scatter x=a");

        ChartDefinition Suggest(string sql) => ReportCharts.Suggest(Reports.Run(snapshot, sql).Results[0].Data);
        check("chart line: suggested", ReportCharts.Write(Suggest("SELECT Area, SUM(Total) AS Total FROM T GROUP BY Area")), "column x=Area y=Total");
        check("chart line: dates make a line", Suggest("SELECT Date, Total FROM T WHERE Date <> ''").Type, "line");
        check("chart line: no numbers, so rows", ReportCharts.Write(Suggest("SELECT Area FROM T")), "column x=Area total=count");

        // samples
        foreach (var (name, sample) in SampleTables.Create())
            foreach (var (title, definition) in sample.ChartDefinitions)
                check($"chart: sample {name}, {title}", sample.BuildChart(title, definition).Problem, null);
    }

    private static bool Fails(string text)
    {
        try
        {
            GridTomlSerializer.Deserialize(text);
            return false;
        }
        catch (FormatException)
        {
            return true;
        }
        catch (CsToml.Error.CsTomlSerializeException)
        {
            return true;
        }
    }
}
