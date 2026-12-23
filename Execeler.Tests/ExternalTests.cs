namespace Exceler;

/// <summary>Tests for external tables: reading feeds, merging them, validation, ID formulas and saving the settings.</summary>
internal static class ExternalTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Reading();
        Modes();
        Validation();
        Ids();
        Shaping();
        Persistence();
        Fetching();
        Messages();
        Running();
        Exchanges();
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
        Check("exchange: request and response", new[] { "GET /o?api_key=HIDDEN HTTP/1.1", "User-Agent: Exceler/1.0",
            "HTTP/1.1 400", "bad key HIDDEN" }.All(hidden.Contains) ? "ok" : hidden, "ok");
        Check("exchange: nothing secret", hidden.Contains("SECRET123") || hidden.Contains("session=abc"), false);
        Check("exchange: keys on request", shown.Contains("api_key=SECRET123") && shown.Contains("session=abc"), true);
    }

    private static void Running()
    {
        string folder = Directory.CreateTempSubdirectory("exceler-run").FullName;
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

        string Error(string data, ExternalSource source)
        {
            var model = Table(new[] { "A" });
            model.External = source;
            return ExternalPull.Apply(Doc(model), "T", data).Error ?? "no error";
        }
        void Says(string name, string error, params string[] parts) =>
            Check(name, parts.All(error.Contains) ? "ok" : error, "ok");

        var api = new ExternalSource { Source = "https://example.test/o?api_key=SECRET123", Mode = "purge" };
        Says("message: where the arrays are", Error(fred, api), "count, observations", "Try setting rows to: observations", "HIDDEN");
        Check("message: no key", Error(fred, api).Contains("SECRET123"), false);
        Says("message: wrong path", Error(fred, api with { Rows = "data" }), "no 'data'", "observations");
        Says("message: wrong key", Error(fred, api with { Rows = "observations", Mode = "upsert", Key = new[] { "Day" } }),
            "'Day'", "date, value");
        Says("message: XML for JSON", Error("<observations/>", api), "The data begins: <observations/>", "looks like XML");
        Says("message: web page for CSV", Error("<!DOCTYPE html><p>Sign in</p>", api with { Format = "csv" }), "web page");
        Says("message: wrong XML path", Error("<o><observation/></o>", api with { Format = "xml", Rows = "item" }),
            "<item>", "observation");

        var result = ExternalPull.Apply(Doc(Table(new[] { "A" }).Also(m => m.External = api with
        {
            Rows = "observations", Nulls = new[] { "." }, Mode = "upsert", Key = new[] { "Date" },
            Columns = new[] { new KeyValuePair<string, string>("Date", "date"), new KeyValuePair<string, string>("CPI", "value") }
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

    private static Feed Read(string text, string format = "json", string layout = "records", string rows = "") =>
        FeedReader.Read(text, new ExternalSource { Format = format, Layout = layout, Rows = rows });

    private static string Fails(Action action)
    {
        try { action(); return "no error"; }
        catch (FormatException) { return "refused"; }
    }

    private static void Reading()
    {
        Check("json records", Show(Read("""{"a":{"b":[{"d":[{"x":1.50,"y":null,"z":{"w":true}},{"x":"=1+1"}]}]}}""",
            rows: "a.b[0].d")), "x|y|z.w: 1.50||1/==1+1||");
        Check("json table", Show(Read("""{"columns":["a","b"],"rows":[[1,"x"]]}""", layout: "table")), "a|b: 1|x");
        Check("json keyed", Show(Read("""{"2025-01-02":{"Close":2}}""", layout: "keyed")), "Key|Close: 2025-01-02|2");
        Check("json arrays", Show(Read("""{"d":["a","b"],"v":[1,2],"n":3}""", layout: "arrays")), "d|v: a|1/b|2");
        Check("json: ID renamed", Show(Read("""[{"id":7}]""")), "Source ID: 7");
        Check("json: NaN refused", Fails(() => Read("""[{"a":NaN}]""")), "refused");
        Check("json: bad path", Fails(() => Read("""{"a":1}""", rows: "b")), "refused");
        Check("json: uneven arrays", Fails(() => Read("""{"a":[1],"b":[]}""", layout: "arrays")), "refused");
        Check("xml", Show(Read("<r><items><i k='1'><v>2</v></i><i k='3'><v>=4</v></i></items></r>", "xml", rows: "items/i")),
            "k|v: 1|2/3|==4");
        Check("xml: DTD refused", Fails(() => Read("<!DOCTYPE r [<!ENTITY e \"x\">]><r><i>&e;</i></r>", "xml")), "refused");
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
        Source = "feed.json", Mode = mode, Key = key.Length == 0 ? Array.Empty<string>() : new[] { key }
    };

    private static List<TableEntry> Doc(GridModel model) => new() { new TableEntry("T", model) };

    private static string Cells(GridModel model, params string[] columns) =>
        string.Join("/", Enumerable.Range(0, model.RowCount)
            .Select(r => string.Join("|", columns.Select(c => model.GetCell(r, model.ResolveColumn(c))))));

    private const string Feed2 = """[{"Date":"d2","V":20},{"Date":"d3","V":3}]""";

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
        Check("repeated key", Refusal("""[{"Date":"d","V":1},{"Date":"d","V":2}]"""), "refused");
        Check("blank key", Refusal("""[{"Date":"","V":1}]"""), "refused");
        Check("no rows never purges", Refusal("[]", "purge"), "refused");
        Check("no key column", Refusal("""[{"V":1}]"""), "refused");

        var again = ExternalPull.Apply(Doc(result.Model!), "T", """[{"Date":"d9"}]""");
        Check("a column that vanishes is refused", again.Model == null, true);

        // A new sheet: placeholder columns and unused rows make way.
        var sheet = Table(new[] { "A", "B" }, new[] { "", "" }, new[] { "", "" });
        sheet.External = Source("purge", "") with { Order = new[] { "V" } };
        result = ExternalPull.Apply(Doc(sheet), "T", """[{"V":10},{"V":9}]""");
        Check("first pull: columns", string.Join(",", result.Model!.Columns.Select(c => c.Header)), "V,ID");
        Check("first pull: ordered as numbers", Cells(result.Model, "V"), "9/10");
    }

    private static void Validation()
    {
        var model = Existing("upsert");
        model.SetValidationDefinitions(new[] { new KeyValuePair<string, string>("Small", "V < 10") });
        var result = ExternalPull.Apply(Doc(model), "T", Feed2);
        Check("validation blocks", result.Model == null && result.Error!.Contains("Small"), true);
        Check("validation passes", ExternalPull.Apply(Doc(model), "T", """[{"Date":"d3","V":3}]""").Error, null);

        model.SetCell(0, 1, "50"); // already failing: not the pull's doing
        Check("old failures don't block", ExternalPull.Apply(Doc(model), "T", """[{"Date":"d3","V":3}]""").Error, null);
        Check("a new one does", ExternalPull.Apply(Doc(model), "T", """[{"Date":"d3","V":30}]""").Model == null, true);

        model.SetValidationDefinitions(new[] { new KeyValuePair<string, string>("Bad", "Nothing > 0") });
        Check("a rule that can't be checked blocks",
            ExternalPull.Apply(Doc(model), "T", """[{"Date":"d3","V":3}]""").Model == null, true);
    }

    private static void Ids()
    {
        var model = Table(new[] { "Series", "Date", "ID" }, new[] { "", "", "" });
        model.SetColumnRules(2, null, "=Series || \"|\" || Date");
        model.External = Source("upsert", "Date");
        var result = ExternalPull.Apply(Doc(model), "T", """[{"Series":"s","Date":"d1"}]""");
        Check("ID formula on import", Cells(result.Model!, "ID"), "s|d1");
        result = ExternalPull.Apply(Doc(result.Model!), "T", """[{"Series":"s","Date":"d1"},{"Series":"s","Date":"d2"}]""");
        Check("ID formula: kept and added", Cells(result.Model!, "ID"), "s|d1/s|d2");

        model.SetColumnRules(2, null, "=Series");
        var clash = ExternalPull.Apply(Doc(model), "T", """[{"Series":"s","Date":"d1"},{"Series":"s","Date":"d2"}]""");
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
            Source = "x", Rows = "data", Where = "period <> \"M13\"", Nulls = new[] { "." },
            Key = new[] { "Date" }, Order = new[] { "Date" },
            Columns = new[]
            {
                new KeyValuePair<string, string>("Date", "TEXT(DATE(year, MID(period, 2, 2), 1), \"yyyy-mm-dd\")"),
                new KeyValuePair<string, string>("CPI", "value")
            }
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
            Source = "https://example.test/a?x=\"1\"&y='2'", Rows = "a.b[0]", Where = "Date <> \"\"", Nulls = new[] { ".", "N/A" },
            Key = new[] { "Date" }, Order = new[] { "Date" }, Fields = new[] { "Date" },
            Columns = new[] { new KeyValuePair<string, string>("Date", "value"), new KeyValuePair<string, string>("Another one", "[a.b]") }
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
        Check("a misspelt setting is reported",
            Fails(() => GridTomlSerializer.Deserialize("[external]\nsource = \"a\"\nkye = \"b\"\n")), "refused");

        string path = Path.Combine(Path.GetTempPath(), $"exceler-external-{Guid.NewGuid():N}.xlrs");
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
        string folder = Directory.CreateTempSubdirectory("exceler-feed").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.json"), "[]", new System.Text.UTF8Encoding(true));
            Check("relative file, BOM dropped", ExternalPull.FetchAsync("a.json", folder).GetAwaiter().GetResult(), "[]");

            File.WriteAllBytes(Path.Combine(folder, "a.csv"), new byte[] { 0x61, 0x0A, 0xE9 });
            Check("csv file in Windows-1252", ExternalPull.FetchAsync("a.csv", folder, true).GetAwaiter().GetResult(), "a\n\u00E9");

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
