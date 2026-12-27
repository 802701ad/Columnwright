namespace Columnwright;

/// <summary>Tests for external tables: reading feeds, merging them, validation, ID formulas and saving the settings.</summary>
internal static class ExternalTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Reading();
        Modes();
        RowOrder();
        Validation();
        Ids();
        Shaping();
        Persistence();
        Fetching();
        Messages();
        Running();
        Exchanges();
        Transforms();
        Assistant();

        var shown = new ExternalSource { Source = "https://example.test/?key=abc", Transform = "SELECT 1" }.Describe();
        Check("panel: settings in use, key hidden", string.Join("|", shown.Select(x => x.Setting + "=" + x.Value)),
            "Source=https://example.test/?key=HIDDEN|Format=json|Query=SELECT 1|Mode=upsert");
    }

    /// <summary>Stands in for the service: gives the replies in turn and keeps what it was sent.</summary>
    private sealed class Replies(params string[] replies) : System.Net.Http.HttpMessageHandler
    {
        public readonly List<string> Sent = new();

        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(
            System.Net.Http.HttpRequestMessage request, CancellationToken cancel)
        {
            Sent.Add(await request.Content!.ReadAsStringAsync(cancel));
            var body = new System.Text.Json.Nodes.JsonObject
            {
                ["choices"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                {
                    ["message"] = new System.Text.Json.Nodes.JsonObject { ["content"] = replies[Sent.Count - 1] }
                })
            };
            return new(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.StringContent(body.ToJsonString()) };
        }
    }

    private static void Assistant()
    {
        const string data = """{"d":[{"when":"SECRETVALUE","n":1},{"n":2},{"n":3},{"n":4},{"n":5},{"n":6}]}""";
        var source = new ExternalSource { Source = "https://example.test/?key=abc", Format = "json" };

        string with = TransformAssistant.Sample(data, source, true), without = TransformAssistant.Sample(data, source, false);
        Check("assistant: sample is shortened", with.Contains("2 more like these") && with.Contains("SECRETVALUE"), true);
        Check("assistant: values left out", without.Contains("when") && !without.Contains("SECRETVALUE"), true);

        var service = new Replies("```sql\nSELEC 1\n```", "Here:\n```sql\nSELECT 1 AS n\n```");
        var answer = TransformAssistant.AskAsync(AiSettings.Default, "json", "the n values", without, false, "", null,
            query => query.StartsWith("SELECT") ? null : "The query failed: syntax error", default, new(service)).GetAwaiter().GetResult();
        Check("assistant: an error that may quote the data is left out",
            TransformAssistant.Prompt("json", "", without, false, "SELECT 1", "row 1 is SECRETVALUE").Contains("SECRETVALUE"), false);
        Check("assistant: a failing query is sent back", (answer.Query, answer.Error, service.Sent.Count),
            ((string?)"SELECT 1 AS n", (string?)null, 2));
        Check("assistant: told what failed", service.Sent[1].Contains("syntax error"), true);
        Check("assistant: no address sent", service.Sent[0].Contains("example.test"), false);

        var table = Table(new[] { "When", "Twice", "ID" }, new[] { "x", "", "" });
        table.SetColumnRules(1, "=When", null);
        string asked = TransformAssistant.Prompt("json", "", without, false, "", null, table);
        Check("assistant: told the table's columns", asked.Contains("\n\"When\"\n") &&
            asked.Contains("works out itself: \"Twice\"") && !asked.Contains("\"ID\"\n"), true);
        var fresh = TransformAssistant.Columns(Table(new[] { "Column1", "Column10", "A" }, new[] { "", "", "" }));
        Check("assistant: placeholder columns aren't wanted", fresh.Fill.Count, 0);
        fresh = TransformAssistant.Columns(Table(new[] { "Column", "Columns2", "Column 1" }, new[] { "", "", "" }));
        Check("assistant: columns that were named are", fresh.Fill.Count, 3);
    }

    private static void Transforms()
    {
        string Run(string data, string query, string format = "json")
        {
            var source = new ExternalSource { Format = format, Transform = query };
            try { return Show(ExternalPull.Preview(data, source)); }
            catch (FormatException ex) { return "refused: " + ex.Message; }
        }
        void Refused(string name, string result) => Check(name, result.StartsWith("refused") ? "refused" : result, "refused");

        const string nested = """{"s":[{"id":"a","d":[{"v":"1.50"},{"v":"-"}]},{"id":"b","d":[{"v":2.5}]}]}""";
        Check("transform: nested arrays", Run(nested,
            "SELECT json_extract(s.value,'$.id') AS Series, nullif(json_extract(d.value,'$.v'),'-') AS V " +
            "FROM json_each(@body,'$.s') s, json_each(s.value,'$.d') d"), "Series|V: a|1.50/a|/b|2.5");
        Check("transform: XML, one or many", Run("<r><o d='x'><v>1</v></o></r>",
            "SELECT json_extract(value,'$.@d') AS d, json_extract(value,'$.v') AS v FROM json_each(@body,'$.r.o')", "xml"),
            "d|v: x|1");
        Check("transform: CSV is a table", Run("a,b\n1,=2", "SELECT b, a FROM data", "csv"), "b|a: ==2|1");
        Check("transform: recursion and repeated names", Run("{}",
            "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<2) SELECT i, i FROM n"), "i|i 2: 1|1/2|2");
        Refused("transform: no other files", Run("{}", "ATTACH DATABASE 'x.db' AS x"));
        Refused("transform: no writing", Run("a\n1", "DELETE FROM data", "csv"));
        Refused("transform: no pragmas", Run("{}", "SELECT * FROM pragma_table_info('x')"));
        Refused("transform: bad SQL", Run("{}", "SELEC 1"));
        Refused("transform: bad JSON", Run("{", "SELECT 1"));

        var model = Table(new[] { "A" });
        model.External = new ExternalSource { Source = "x", Mode = "purge", Transform = "SELECT 1 AS n\nUNION SELECT 2" };
        Check("transform survives the text view",
            GridTomlSerializer.Deserialize(GridTomlSerializer.Serialize(model)).External?.Transform, model.External.Transform);
    }

    private static void Exchanges()
    {
        using var listener = new System.Net.HttpListener();
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        string host = $"localhost:{((System.Net.IPEndPoint)probe.LocalEndpoint).Port}";
        probe.Stop();
        listener.Prefixes.Add($"http://{host}/");
        listener.Start();
        var serve = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            context.Response.StatusCode = 400;
            context.Response.Headers.Add("Set-Cookie", "session=abc");
            var bytes = System.Text.Encoding.UTF8.GetBytes("bad key SECRET123");
            context.Response.OutputStream.Write(bytes);
            context.Response.Close();
        });

        var model = Existing("upsert");
        model.External = model.External! with { Source = $"http://{host}/o?api_key=SECRET123" };
        var result = ExternalPull.RunAsync(Doc(model), new[] { "T" }, null).GetAwaiter().GetResult()[0];
        serve.GetAwaiter().GetResult();
        string hidden = result.Exchange!.Describe(false), shown = result.Exchange.Describe(true);
        Check("exchange: request and response", new[] { "GET /o?api_key=HIDDEN HTTP/1.1",
            "User-Agent: Columnwright/1.0", "HTTP/1.1 400", "bad key HIDDEN" }.All(hidden.Contains) ? "ok" : hidden, "ok");
        Check("exchange: nothing secret", hidden.Contains("SECRET123") || hidden.Contains("session=abc"), false);
        Check("exchange: keys on request", shown.Contains("api_key=SECRET123") && shown.Contains("session=abc"), true);
    }

    private static void Running()
    {
        string folder = Directory.CreateTempSubdirectory("columnwright-run").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "feed.json"), Feed2);
            var missing = Existing("upsert");
            missing.External = missing.External! with { Source = "none.json" };
            var tables = new List<TableEntry> { new("T", Existing("upsert")), new("U", missing) };
            var results = ExternalPull.RunAsync(tables, new[] { "T", "U" }, folder).GetAwaiter().GetResult();
            Check("run: one pulled, one not", string.Join(",", results.Select(r => r.Model != null)), "True,False");
            Check("run: tables untouched", Cells(tables[0].Model, "V"), "1/2/");

            results = ExternalPull.RunAsync(tables, new[] { "T" }, folder, null, new CancellationToken(true)).GetAwaiter().GetResult();
            Check("run: cancelled before starting", results[0].Error, "Cancelled.");

            // Cancelling once the first table is in keeps it.
            tables[1] = new("U", Existing("upsert"));
            using var stop = new CancellationTokenSource();
            var progress = new Now(status => { if (status.Result?.Table == "T") stop.Cancel(); });
            results = ExternalPull.RunAsync(tables, new[] { "T", "U" }, folder, progress, stop.Token).GetAwaiter().GetResult();
            Check("run: cancel keeps what was done", results[0].Model != null && results.Count == 2, true);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A refusal has to say enough to fix the settings; the data here is shaped like FRED's API.</summary>
    private static void Messages()
    {
        const string fred = """{"count":2,"observations":[{"date":"2025-01-01","value":"319.1"},{"date":"2025-02-01","value":"."}]}""";
        const string query = "SELECT json_extract(value,'$.date') AS Date, nullif(json_extract(value,'$.value'),'.') AS CPI " +
                             "FROM json_each(@body,'$.observations')";

        string Error(string data, ExternalSource source)
        {
            var model = Table(new[] { "A" });
            model.External = source;
            return ExternalPull.Apply(Doc(model), "T", data).Error ?? "no error";
        }
        void Says(string name, string error, params string[] parts) =>
            Check(name, parts.All(error.Contains) ? "ok" : error, "ok");

        var api = new ExternalSource { Source = "https://example.test/o?api_key=SECRET123", Mode = "purge", Transform = query };
        Says("message: no query", Error(fred, api with { Transform = "" }), "no query", "HIDDEN");
        Check("message: no key", Error(fred, api with { Transform = "" }).Contains("SECRET123"), false);
        Says("message: no rows", Error("""{"observations":[]}""", api), "no rows");
        Says("message: wrong key", Error(fred, api with { Mode = "upsert", Key = new[] { "Day" } }), "'Day'", "Date, CPI");
        Says("message: XML for JSON", Error("<observations/>", api), "The data begins: <observations/>", "looks like XML");
        Says("message: web page for CSV", Error("<!DOCTYPE html><p>Sign in</p>", api with { Format = "csv" }), "web page");

        var result = ExternalPull.Apply(Doc(Table(new[] { "A" }).Also(m => m.External = api with
        {
            Mode = "upsert", Key = new[] { "Date" }
        })), "T", fred);
        Check("FRED settings in the guide work", result.Error ?? Cells(result.Model!, "Date", "CPI"),
            "2025-01-01|319.1/2025-02-01|");
    }
    /// <summary>Progress reported on the caller's own thread, so that a test can act on it at once.</summary>
    private sealed class Now(Action<PullStatus> report) : IProgress<PullStatus>
    {
        public void Report(PullStatus value) => report(value);
    }

    private static GridModel Also(this GridModel model, Action<GridModel> change)
    {
        change(model);
        return model;
    }

    private static string Show(Feed feed) =>
        string.Join("|", feed.Columns) + ": " + string.Join("/", feed.Rows.Select(r => string.Join("|", r)));

    private static Feed Read(string text, string format = "json", string query = "") =>
        FeedReader.Read(text, new ExternalSource { Format = format, Transform = query });

    private static string Fails(Action action)
    {
        try { action(); return "no error"; }
        catch (FormatException) { return "refused"; }
    }

    private static void Reading()
    {
        Check("json: needs a query", Fails(() => Read("""[{"a":1}]""")), "refused");
        Check("json: a leading = stays text", Show(Read("""[{"x":"=1+1"}]""",
            query: "SELECT json_extract(value,'$.x') AS x FROM json_each(@body)")), "x: ==1+1");
        Check("json: ID renamed", Show(Read("{}", query: "SELECT 7 AS id")), "Source ID: 7");
        Check("json: NaN refused", Fails(() => Read("""[{"a":NaN}]""", query: "SELECT 1")), "refused");
        Check("xml: DTD refused", Fails(() => Read("<!DOCTYPE r [<!ENTITY e \"x\">]><r><i>&e;</i></r>", "xml", "SELECT 1")), "refused");
        Check("toml", Show(Read("[columns]\na = { formula = \"1\" }\n[[rows]]\na = \"==x\"\nb = \"=1\"\n", "toml")),
            "a|b: ==x|==1");
        Check("csv", Show(Read("\r\nid,name,note\r\n1,\"Smith, A\",\"two\nlines\"\r\n\r\n2,=1+1\r\n", "csv")),
            "Source ID|name|note: 1|Smith, A|two\nlines/2|==1+1|");
        Check("csv: semicolons", Show(Read("a;b\n1,5;2", "csv")), "a|b: 1,5|2");
        Check("csv: repeated and blank names", Show(Read("a,a,,\n1,2,3,", "csv")), "a|a 2|Column3: 1|2|3");
        Check("csv: a value under no name", Fails(() => Read("a,b\n1,2,3", "csv")), "refused");
        Check("csv: nothing", Show(Read("", "csv")), ": ");
    }
    private static GridModel Table(string[] columns, params string[][] rows)
    {
        var model = new GridModel();
        foreach (string c in columns) model.AddColumn(c);
        foreach (var row in rows) model.AddRow(row);
        return model;
    }

    private static ExternalSource Source(string mode = "upsert", string key = "Date") => new()
    {
        Source = "feed.json", Format = "csv", Mode = mode, Key = key.Length == 0 ? Array.Empty<string>() : new[] { key }
    };

    private static List<TableEntry> Doc(GridModel model) => new() { new TableEntry("T", model) };

    private static string Cells(GridModel model, params string[] columns) =>
        string.Join("/", Enumerable.Range(0, model.RowCount)
            .Select(r => string.Join("|", columns.Select(c => model.GetCell(r, model.ResolveColumn(c))))));

    private const string Feed2 = "Date,V\nd2,20\nd3,3";

    private static GridModel Existing(string mode)
    {
        var model = Table(new[] { "Date", "V", "Note", "ID" },
            new[] { "d1", "1", "first", "i1" }, new[] { "d2", "2", "mine", "i2" }, new[] { "", "", "", "blank" });
        model.External = Source(mode);
        return model;
    }

    private static void Modes()
    {
        var model = Existing("upsert");
        var result = ExternalPull.Apply(Doc(model), "T", Feed2);
        Check("upsert: ok", result.Error, null);
        Check("upsert: rows", Cells(result.Model!, "Date", "V", "Note"), "d1|1|first/d2|20|mine/d3|3|");
        Check("upsert: counts", (result.Added, result.Changed, result.Removed), (1, 1, 0));
        Check("upsert: ID kept", result.Model!.GetSource(1, result.Model.IdColumn), "i2");
        Check("upsert: original untouched", Cells(model, "V"), "1/2/");
        Check("upsert: fields noted", string.Join(",", result.Model.External!.Fields), "Date,V");

        result = ExternalPull.Apply(Doc(Existing("add")), "T", Feed2);
        Check("add: rows", Cells(result.Model!, "Date", "V"), "d1|1/d2|2/d3|3");

        result = ExternalPull.Apply(Doc(Existing("purge")), "T", Feed2);
        Check("purge: rows", Cells(result.Model!, "Date", "V", "Note"), "d2|20|mine/d3|3|");
        Check("purge: counts", (result.Added, result.Changed, result.Removed), (1, 1, 1));
        Check("purge: ID kept", result.Model!.GetSource(0, result.Model.IdColumn), "i2");

        string Refusal(string text, string mode = "upsert") =>
            ExternalPull.Apply(Doc(Existing(mode)), "T", text).Model == null ? "refused" : "applied";
        Check("repeated key", Refusal("Date,V\nd,1\nd,2"), "refused");
        Check("blank key", Refusal("Date,V\n,1"), "refused");
        Check("no rows never purges", Refusal("Date,V", "purge"), "refused");
        Check("no key column", Refusal("V\n1"), "refused");

        var again = ExternalPull.Apply(Doc(result.Model!), "T", "Date\nd9");
        Check("a column that vanishes is refused", again.Model == null, true);

        // A new sheet: placeholder columns and unused rows make way.
        var sheet = Table(new[] { "Column1", "Column2", "B" }, new[] { "", "", "" }, new[] { "", "", "" });
        sheet.External = Source("purge", "") with { Order = new[] { "V" } };
        result = ExternalPull.Apply(Doc(sheet), "T", "V\n10\n9");
        Check("first pull: columns", string.Join(",", result.Model!.Columns.Select(c => c.Header)), "V,ID");
        Check("first pull: ordered as numbers", Cells(result.Model, "V"), "9/10");
        result = ExternalPull.Apply(Doc(sheet), "T", "V\nYear 10\nYear 2\nYear 1");
        Check("first pull: numbers inside text too", Cells(result.Model!, "V"), "Year 1/Year 2/Year 10");
    }

    private static void RowOrder()
    {
        // The rows arrive in another order than the table has them in.
        string? Warned(string formula, string text, string mode = "purge", params string[] order)
        {
            var model = Table(new[] { "Date", "V", "Calc", "ID" }, new[] { "d2", "2", formula, "i2" }, new[] { "d3", "3", "", "i3" });
            model.External = Source(mode) with { Order = order };
            var result = ExternalPull.Apply(Doc(model), "T", text);
            Check("row order: still pulled", result.Error, null);
            return result.Warning;
        }
        const string Swapped = "Date,V\nd3,3\nd2,2", Same = "Date,V\nd1,1\nd2,2\nd3,3";
        Check("row order: warned", Warned("=LAG(V)", Swapped)?.Contains("choose the table's order"), true);
        Check("row order: said in the formula", Warned("=LAG(V ORDER BY Date)", Swapped), null);
        Check("row order: nothing goes by it", Warned("=COLUMN_SUM(V)", Swapped), null);
        Check("row order: only new rows", Warned("=LAG(V)", Same, "upsert", "Date"), null);
        Check("row order: sorted by the pull", Warned("=LAG(V)", "Date,V\nd2,9\nd3,1", "upsert", "V")?.Length > 0, true);
    }

    private static void Validation()
    {
        var model = Existing("upsert");
        model.SetValidationDefinitions(new[] { new KeyValuePair<string, string>("Small", "V < 10") });
        var result = ExternalPull.Apply(Doc(model), "T", Feed2);
        Check("validation blocks", result.Model == null && result.Error!.Contains("Small"), true);
        Check("validation passes", ExternalPull.Apply(Doc(model), "T", "Date,V\nd3,3").Error, null);

        model.SetCell(0, 1, "50"); // already failing: not the pull's doing
        Check("old failures don't block", ExternalPull.Apply(Doc(model), "T", "Date,V\nd3,3").Error, null);
        Check("a new one does", ExternalPull.Apply(Doc(model), "T", "Date,V\nd3,30").Model == null, true);

        model.SetValidationDefinitions(new[] { new KeyValuePair<string, string>("Bad", "Nothing > 0") });
        Check("a validation that can't be checked blocks",
            ExternalPull.Apply(Doc(model), "T", "Date,V\nd3,3").Model == null, true);
    }

    private static void Ids()
    {
        var model = Table(new[] { "Series", "Date", "ID" }, new[] { "", "", "" });
        model.SetColumnRules(2, null, "=Series || \"|\" || Date");
        model.External = Source("upsert", "Date");
        var result = ExternalPull.Apply(Doc(model), "T", "Series,Date\ns,d1");
        Check("ID formula on import", Cells(result.Model!, "ID"), "s|d1");
        result = ExternalPull.Apply(Doc(result.Model!), "T", "Series,Date\ns,d1\ns,d2");
        Check("ID formula: kept and added", Cells(result.Model!, "ID"), "s|d1/s|d2");

        model.SetColumnRules(2, null, "=Series");
        var clash = ExternalPull.Apply(Doc(model), "T", "Series,Date\ns,d1\ns,d2");
        Check("ID formula: repeats refused", clash.Model == null, true);

        var typed = Table(new[] { "a", "ID" }, new[] { "x", "" }, new[] { "", "" });
        typed.SetColumnRules(1, null, "=UPPER(a)");
        RowIds.Ensure(typed);
        Check("ID formula when IDs are given out", Cells(typed, "ID"), "X/");

        string refused = "no error";
        try { typed.SetColumnRules(1, "a", null); }
        catch (InvalidOperationException) { refused = "refused"; }
        Check("ID can't follow a formula", refused, "refused");

        var read = GridTomlSerializer.Deserialize(GridTomlSerializer.Serialize(typed));
        Check("ID formula survives the text view", read.Columns[1].Default, "=UPPER(a)");
    }

    private static void Shaping()
    {
        var model = Table(new[] { "A" }, new[] { "" });
        model.External = new ExternalSource
        {
            Source = "x", Key = new[] { "Date" }, Order = new[] { "Date" },
            Transform = "SELECT json_extract(value,'$.year') || '-' || substr(json_extract(value,'$.period'),2) || '-01' AS Date,\n" +
                        "       nullif(json_extract(value,'$.value'),'.') AS CPI\n" +
                        "FROM json_each(@body,'$.data') WHERE json_extract(value,'$.period') <> 'M13'"
        };
        var result = ExternalPull.Apply(Doc(model), "T", """
            {"data":[{"year":"2025","period":"M13","value":"9"},
                     {"year":"2025","period":"M02","value":"."},
                     {"year":"2025","period":"M01","value":"319.086"}]}
            """);
        Check("shaping: ok", result.Error, null);
        Check("shaping: rows", Cells(result.Model!, "Date", "CPI"), "2025-01-01|319.086/2025-02-01|");
        var bare = Table(new[] { "A" });
        bare.SetSharedFunctionDefinitions(new[] { new KeyValuePair<string, string>("Symbol", "() => \"A B\"") });
        bare.External = new ExternalSource { Source = "=\"feeds/\" || URLENCODE(Symbol()) || \".json\"" };
        Check("source formula", ExternalPull.ResolveSource(bare), "feeds/A%20B.json");
        bare.External = bare.External with { Source = "=A" };
        Check("source formula sees no columns", Fails(() => ExternalPull.ResolveSource(bare)), "refused");
    }

    private static void Persistence()
    {
        var model = Table(new[] { "Date" }, new[] { "d" });
        var source = new ExternalSource
        {
            Source = "https://example.test/a?x=\"1\"&y='2'", Transform = "SELECT \"a\" AS Date\nFROM data",
            Key = new[] { "Date" }, Order = new[] { "Date" }, Fields = new[] { "Date" }
        };
        model.External = source;

        void Same(string name, ExternalSource? read)
        {
            Check(name + ": source", read?.Source, source.Source);
            Check(name + ": all", read?.ToToml(), source.ToToml());
        }

        string text = GridTomlSerializer.Serialize(model);
        Same("text view", GridTomlSerializer.Deserialize(text).External);
        Same("clone", model.Clone().External);
        Check("export leaves the source out", GridTomlSerializer.Serialize(model, 10, null).Contains("[external]"), false);
        var old = GridTomlSerializer.ParseExternal(
            "[external]\nsource = \"a\"\nrows = \"d\"\nwhere = \"1\"\n\n[external.columns]\nX = \"y\"\n");
        Check("settings no longer used don't stop a file opening", old?.Source, "a");
        Check("a misspelt setting is reported",
            Fails(() => GridTomlSerializer.Deserialize("[external]\nsource = \"a\"\nkye = \"b\"\n")), "refused");

        string path = Path.Combine(Path.GetTempPath(), $"columnwright-external-{Guid.NewGuid():N}.clrs");
        try
        {
            SqliteTableStore.Save(path, Doc(model), overwriteTarget: true);
            Same("database", SqliteTableStore.Load(path)[0].Model.External);
        }
        finally
        {
            File.Delete(path);
        }
        Same("archive", TomlArchiveStore.Load(TomlArchiveStore.SaveToBytes(Doc(model)))[0].Model.External);
    }

    private static void Fetching()
    {
        string folder = Directory.CreateTempSubdirectory("columnwright-feed").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.json"), "[]", new System.Text.UTF8Encoding(true));
            Check("relative file, BOM dropped", ExternalPull.FetchAsync("a.json", folder).GetAwaiter().GetResult(), "[]");

            File.WriteAllBytes(Path.Combine(folder, "a.csv"), new byte[] { 0x61, 0x0A, 0xE9 });
            Check("csv file in Windows-1252", ExternalPull.FetchAsync("a.csv", folder, new ExternalSource { Format = "csv" }).GetAwaiter().GetResult(), "a\n\u00E9");

            string Why(string location, string? from)
            {
                try { ExternalPull.FetchAsync(location, from).GetAwaiter().GetResult(); return "read"; }
                catch (IOException) { return "refused"; }
            }
            Check("relative path needs a saved database", Why("a.json", null), "refused");
            Check("missing file", Why("b.json", folder), "refused");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
