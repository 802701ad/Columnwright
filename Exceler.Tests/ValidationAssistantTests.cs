using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Exceler;

internal static class ValidationAssistantTests
{
    // Stands in for the service, giving one reply after another.
    private sealed class Service : HttpMessageHandler
    {
        public readonly Queue<string> Replies = new();
        public readonly List<string> Sent = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Sent.Add(await request.Content!.ReadAsStringAsync(cancel));
            if (Replies.Count == 0) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var reply = new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject { ["content"] = Replies.Dequeue() }
                })
            };
            return new HttpResponseMessage { Content = new StringContent(reply.ToJsonString()) };
        }
    }

    private static string Validations(params (string Name, string Formula)[] validations) => "Here:\n```json\n" + new JsonObject
    {
        ["validations"] = new JsonArray(validations.Select(r => (JsonNode)new JsonObject
        {
            ["name"] = r.Name,
            ["formula"] = r.Formula,
            ["reason"] = "because"
        }).ToArray()),
        ["note"] = "Are returns negative?"
    }.ToJsonString() + "\n```";

    public static void Run(Action<string, object?, object?> check)
    {
        var model = new GridModel();
        model.AddColumn("Customer");
        model.AddColumn("Qty");
        model.AddRow("Zebedee", "3");
        model.AddRow("Quillon", "-1");
        var tables = new List<TableEntry> { new("Sales", model) };

        var service = new Service();
        var client = new HttpClient(service);
        var assistant = new ValidationAssistant(SqlAssistantSettings.Default, tables, "Sales", client);

        service.Replies.Enqueue(Validations(("Qty is positive", "Qty > 0"), ("Bad", "Nope > 0")));
        service.Replies.Enqueue(Validations(("Qty is positive", "Qty > 0"), ("Named", "Customer <> \"\"")));
        string? error = assistant.SuggestAsync("invoices", false, CancellationToken.None).GetAwaiter().GetResult();
        check("validations: suggested", error, null);
        check("validations: a broken one is sent back", service.Sent.Count, 2);
        check("validations: with its error", service.Sent[1].Contains("Nope"), true);
        check("validations: mended", assistant.Proposals.All(p => p.Error == null), true);
        check("validations: failing rows", string.Join(",", assistant.Proposals[0].FailingRows), "1");
        check("validations: met", assistant.Proposals[1].FailingRows.Count, 0);
        check("validations: note", assistant.Note, "Are returns negative?");
        check("validations: no values are sent", service.Sent.Any(s => s.Contains("Zebedee") || s.Contains("Quillon")), false);
        check("validations: nothing is added", model.ValidationDefinitions.Count, 0);
        check("validations: values when asked", assistant.Describe(includeSamples: true).Contains("Zebedee"), true);

        check("validations: a failure is reported",
            assistant.ReviseAsync("again", "Named", CancellationToken.None).GetAwaiter().GetResult() != null, true);
        check("validations: and keeps the list", assistant.Proposals.Count, 2);

        for (int i = 0; i < 3; i++) service.Replies.Enqueue(Validations(("Q", "SQL(\"SELECT 1\")"), ("R", "Qty >")));
        int before = service.Sent.Count;
        assistant.ReviseAsync("more", null, CancellationToken.None).GetAwaiter().GetResult();
        check("validations: gives up after two repairs", service.Sent.Count - before, 3);
        check("validations: and says why", assistant.Proposals.All(p => p.Error != null), true);

        service.Replies.Enqueue("I can't.");
        check("validations: not a list",
            assistant.ReviseAsync("x", null, CancellationToken.None).GetAwaiter().GetResult() != null, true);

        var priced = new GridModel();
        priced.AddColumn("Qty");
        priced.AddColumn("Total");
        priced.AddColumn("Typed");
        priced.AddRow("2", "", "=Qty * 3");
        priced.SetColumnRules(1, "=Qty * 10", null);
        assistant = new ValidationAssistant(SqlAssistantSettings.Default, new List<TableEntry> { new("P", priced) }, "P", client);
        service.Replies.Enqueue(Validations(("Total", "Total > 0"), ("Sum", "COLUMN_SUM(Total) > 0"),
            ("Both", "Total >= Qty"), ("Typed", "Typed > 0"), ("Qty", "Qty > 0")));
        before = service.Sent.Count;
        assistant.SuggestAsync("", false, CancellationToken.None).GetAwaiter().GetResult();
        check("validations: none on calculated columns", string.Join(",", assistant.Proposals.Select(p => p.Name)), "Qty");
        check("validations: left out without asking again", service.Sent.Count - before, 1);
        string told = assistant.Describe(includeSamples: false);
        check("validations: calculated columns are marked",
            told.Contains("Total (calculated)") && told.Contains("Typed (calculated)") && !told.Contains("Qty (calculated)"), true);

        var empty = new GridModel();
        empty.AddColumn("Qty");
        assistant = new ValidationAssistant(SqlAssistantSettings.Default, new List<TableEntry> { new("E", empty) }, "E", client);
        for (int i = 0; i < 3; i++) service.Replies.Enqueue(Validations(("Unknown", "Nope > 0"), ("Fine", "Qty > 0")));
        assistant.SuggestAsync("", false, CancellationToken.None).GetAwaiter().GetResult();
        check("validations: empty table finds unknown names", assistant.Proposals[0].Error != null, true);
        check("validations: empty table has no failures",
            assistant.Proposals[1].Error == null && !assistant.Proposals[1].TableFails, true);
        check("validations: empty table is left alone", empty.RowCount, 0);

        // the same request and reply, carried by hand to the user's own assistant
        var own = new ValidationAssistant(null, tables, "Sales", client);
        before = service.Sent.Count;
        string prompt = own.Prompt("invoices", false);
        check("validations: the prompt says what is wanted",
            prompt.Contains("TABLE Sales") && prompt.Contains("FROM THE USER: invoices"), true);
        check("validations: the prompt has no values", prompt.Contains("Zebedee"), false);
        check("validations: the prompt is not taken as a reply", own.Accept(prompt) != null, true);
        check("validations: a pasted reply", own.Accept(Validations(("Qty is positive", "Qty > 0"), ("Bad", "Nope > 0"))), null);
        check("validations: is checked", own.Proposals.Count(p => p.Error != null), 1);
        check("validations: other text is refused", own.Accept("hello") != null, true);
        check("validations: and keeps the pasted list", own.Proposals.Count, 2);
        check("validations: nothing went to the service", service.Sent.Count, before);
    }
}
