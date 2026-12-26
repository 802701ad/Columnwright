using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Columnwright;

internal static class SqlAssistantTests
{
    // Stands in for the service, so that no test goes to the network.
    private sealed class Service : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Reply = "";
        public string Sent = "";
        public TimeSpan? RetryAfter;
        public bool Silent; // never answers

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Sent = await request.Content!.ReadAsStringAsync(cancel);
            if (Silent) await Task.Delay(Timeout.Infinite, cancel);
            var response = new HttpResponseMessage(Status) { Content = new StringContent(Reply) };
            if (RetryAfter is { } delay) response.Headers.RetryAfter = new(delay);
            return response;
        }
    }

    private static string Reply(string content, string finish = "stop") => new JsonObject
    {
        ["choices"] = new JsonArray(new JsonObject
        {
            ["finish_reason"] = finish,
            ["message"] = new JsonObject { ["content"] = content }
        })
    }.ToJsonString();

    public static void Run(Action<string, object?, object?> check)
    {
        var model = new GridModel();
        model.AddColumn("Customer");
        model.AddRow("Zebedee");
        using (var data = SqliteTableStore.CreateSavedSnapshot(null, new List<TableEntry> { new("Sales", model) }))
        {
            string bare = DataDictionary.Build(data, includeSamples: false);
            check("assistant: names are listed", bare.Contains("\"Sales\"") && bare.Contains("\"Customer\""), true);
            check("assistant: no values unless asked", bare.Contains("Zebedee"), false);
            check("assistant: values when asked", DataDictionary.Build(data, includeSamples: true).Contains("'Zebedee'"), true);
        }

        var service = new Service();
        var client = new HttpClient(service);
        SqlAnswer Ask() => SqlAssistant.AskAsync(AiSettings.Default, "-- dictionary", "how many?",
            CancellationToken.None, client).GetAwaiter().GetResult();

        service.Reply = Reply("Here it is:\n```sql\nSELECT 1\nFROM t;\n```\n");
        check("assistant: fenced reply", Ask().Sql, "SELECT 1\r\nFROM t;");
        check("assistant: question is sent", service.Sent.Contains("how many?"), true);
        service.Reply = Reply("  SELECT 2;  ");
        check("assistant: bare reply", Ask().Sql, "SELECT 2;");

        service.Reply = Reply("SELECT", "length");
        check("assistant: cut off", Ask().Sql, null);
        service.Reply = Reply("");
        check("assistant: empty", Ask().Sql, null);
        foreach (string bad in new[] { "<html>", "{}", "{\"choices\":[]}", "null" })
        {
            service.Reply = bad;
            check($"assistant: unreadable {bad}", Ask().Error != null, true);
        }
        service.Status = HttpStatusCode.TooManyRequests;
        check("assistant: busy", Ask().Error!.Contains("limit") && Ask().Error!.Contains("copy"), true);
        service.RetryAfter = TimeSpan.FromSeconds(707463);
        check("assistant: long wait is said", Ask().Error!.Contains("9 days"), true);
        service.Status = HttpStatusCode.NotFound;
        check("assistant: refused", Ask().Error!.Contains("404"), true);

        // If nothing ended the wait, WaitAsync does, with an exception.
        service.Silent = true;
        (string? Reply, string? Error) Wait(CancellationToken cancel, TimeSpan patience) =>
            AiClient.ChatAsync(AiSettings.Default, new JsonArray(), cancel, client, patience)
                .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        check("assistant: no answer in time", Wait(CancellationToken.None, TimeSpan.FromMilliseconds(50)), ((string?)null, (string?)"The AI did not answer in time."));
        using (var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50)))
        {
            bool cancelled = false;
            try { Wait(stop.Token, TimeSpan.FromMinutes(1)); }
            catch (OperationCanceledException) { cancelled = true; }
            check("assistant: stopped by the user is no error to report", cancelled, true);
        }

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        check("assistant: default settings", AiSettings.Load(path).Settings, AiSettings.Default);
        try
        {
            File.WriteAllText(path, "{\"url\":\"http://localhost:11434/v1\",\"model\":\"m\"}");
            check("assistant: local server", AiSettings.Load(path).Settings,
                new AiSettings("http://localhost:11434/v1", "m"));
            foreach (string bad in new[] { "{\"url\":\"http://example.com/v1\"}", "{", "[]", "{\"url\":5}" })
            {
                File.WriteAllText(path, bad);
                check($"assistant: bad settings {bad}", AiSettings.Load(path).Settings, null);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
