using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Exceler;

/// <summary>A query for the transform box. <see cref="Error"/> says what is still wrong with it, if anything.</summary>
internal sealed record TransformAnswer(string? Query, string? Error);

/// <summary>
/// Has a language model write an <see cref="ExternalSource.Transform"/>: either through the service
/// <see cref="SqlAssistant"/> uses, or as a prompt to paste into any assistant. The source's address is never part of it.
/// </summary>
internal static class TransformAssistant
{
    private const int MaxSample = 20_000, MaxItems = 4, MaxText = 120, MaxProperties = 60;

    private const string Wanted = "Make one row for each record in the data, with clearly named columns.";

    private static string Instructions(string format)
    {
        string given = format switch
        {
            "json" => "The data is JSON, bound to the parameter @body. Read it with json_each and json_extract.",
            "xml" => "The data was XML and is now JSON, bound to the parameter @body. Attributes are \"@name\" and text " +
                     "beside them \"#text\"; an element with attributes or children is always an array. " +
                     "Read it with json_each and json_extract.",
            _ => "The data is in a table called data, every column text."
        };
        return "You write one SQLite SELECT statement that turns data from a web service or file into table rows. " +
               given + " Quote JSON keys that aren't plain words, as in '$.\"a-b\"'. Dates must come out as yyyy-mm-dd " +
               "text, blank or missing values as NULL, and numbers as written. Don't include a column called ID. " +
               "Only reading is allowed: no other statements, pragmas or attached files. " +
               "Reply with the query and nothing else.";
    }

    /// <summary>
    /// The table's columns a query can fill, and those it must leave alone because the table works them out. A new
    /// sheet's placeholder columns count as neither: they make way on the first pull.
    /// </summary>
    public static (List<(string Name, string? Type)> Fill, List<string> Leave) Columns(GridModel model)
    {
        bool unused = model.External?.Fields.Count is null or 0 &&
                      Enumerable.Range(0, model.RowCount).All(model.IsBlankRow);
        var fill = new List<(string, string?)>();
        var leave = new List<string>();
        foreach (var column in model.Columns)
        {
            if (RowIds.IsIdColumn(column.Header)) continue;
            if (unused && column.Header is [>= 'A' and <= 'J'] && !GridTomlSerializer.HasSettings(column)) continue;
            if (column.Formula != null || column.Format is { IsBacklinks: true } or { IsMultiLink: true }) leave.Add(column.Header);
            else fill.Add((column.Header, column.Format?.Type));
        }
        return (fill, leave);
    }

    // What the query is told about the table, or nothing for a table with no columns of its own yet.
    private static string Table(GridModel? model)
    {
        if (model == null) return string.Empty;
        var (fill, leave) = Columns(model);
        var text = new StringBuilder();
        if (fill.Count > 0)
        {
            text.Append("\nTHE TABLE THE ROWS GO INTO already has these columns. Give each result column that corresponds to " +
                        "one of them exactly its name, in double quotes, and a value that suits its type. Don't make up data " +
                        "for columns with no counterpart. Other data may be added under new names.\n");
            foreach (var (name, type) in fill)
                text.Append("\"").Append(name).Append('"').Append(type == null ? string.Empty : $" ({type})").Append('\n');
        }
        if (leave.Count > 0)
            text.Append("\nDo not return these columns, which the table works out itself: ")
                .Append(string.Join(", ", leave.Select(n => $"\"{n}\""))).Append('\n');
        return text.ToString();
    }

    /// <summary>
    /// A small picture of the data: its shape, with a few elements of each array. Without
    /// <paramref name="values"/> only the names and types are given.
    /// </summary>
    public static string Sample(string text, ExternalSource source, bool values)
    {
        string sample;
        if (source.Format is "json" or "xml")
        {
            using var document = JsonDocument.Parse(FeedTransform.Body(text, source.Format));
            sample = Shrink(document.RootElement, values, 0)?.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }) ?? "null";
        }
        else
        {
            var feed = FeedReader.Read(text, source with { Transform = string.Empty });
            var lines = new List<string> { "Columns: " + string.Join(", ", feed.Columns.Select(c => $"\"{c}\"")) };
            if (values)
                lines.AddRange(feed.Rows.Take(MaxItems + 1).Select(r => string.Join(" | ", r.Select(Cut))));
            lines.Add($"({feed.Rows.Count:N0} rows)");
            sample = string.Join('\n', lines);
        }
        return sample.Length > MaxSample ? sample[..MaxSample] + "\n... (cut)" : sample;
    }

    private static string Cut(string value) => value.Length > MaxText ? value[..MaxText] + "..." : value;

    private static JsonNode? Shrink(JsonElement element, bool values, int depth)
    {
        if (depth > 12) return "...";
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var made = new JsonObject();
                foreach (var property in element.EnumerateObject().Take(MaxProperties))
                    made[property.Name] = Shrink(property.Value, values, depth + 1);
                int left = element.EnumerateObject().Count() - MaxProperties;
                if (left > 0) made["..."] = $"{left} more properties";
                return made;
            case JsonValueKind.Array:
                var items = new JsonArray(element.EnumerateArray().Take(MaxItems)
                    .Select(e => Shrink(e, values, depth + 1)).ToArray());
                if (element.GetArrayLength() > MaxItems)
                    items.Add((JsonNode?)$"... {element.GetArrayLength() - MaxItems:N0} more like these");
                return items;
            case JsonValueKind.String:
                return values ? Cut(element.GetString()!) : "text";
            case JsonValueKind.Number:
                return values ? JsonNode.Parse(element.GetRawText()) : 0;
            case JsonValueKind.Null:
                return null;
            default:
                return values ? element.GetBoolean() : false;
        }
    }

    private static string Question(string request, string sample, bool values, string query, string? problem,
        GridModel? table)
    {
        var text = new StringBuilder();
        text.Append("WHAT I WANT: ").Append(request.Trim().Length > 0 ? request.Trim() : Wanted).Append("\n\n");
        text.Append(values ? "A SAMPLE OF THE DATA" : "THE SHAPE OF THE DATA (values are left out)")
            .Append(", long arrays shortened:\n").Append(sample).Append('\n');
        text.Append(Table(table));
        if (query.Trim().Length > 0) text.Append("\nTHE QUERY SO FAR, to change as asked:\n").Append(query.Trim()).Append('\n');
        // Other errors can quote the data; a failing query's own message doesn't.
        if (problem != null && !values && !problem.StartsWith("The query ", StringComparison.Ordinal) && problem != ExternalPull.NoRows)
            problem = "It failed; the message is left out because it may quote the data.";
        if (problem != null) text.Append("\nWHAT IS WRONG WITH IT:\n").Append(problem).Append('\n');
        return text.ToString();
    }

    /// <summary>Everything an assistant needs, as one text to paste into it.</summary>
    public static string Prompt(string format, string request, string sample, bool values, string query, string? problem,
        GridModel? table = null) =>
        Instructions(format) + "\n\n" + Question(request, sample, values, query, problem, table);

    /// <summary>A query from a reply or a paste that may have Markdown fences and prose around it.</summary>
    public static string Extract(string reply) =>
        Regex.IsMatch(reply, "```") ? SqlAssistant.ExtractSql(reply) : reply.Trim().ReplaceLineEndings("\r\n");

    /// <summary>
    /// Asks the service for a query and tries it with <paramref name="attempt"/>, which gives what is wrong or null. A
    /// query that fails is sent back once. Cancelling throws.
    /// </summary>
    public static async Task<TransformAnswer> AskAsync(SqlAssistantSettings settings, string format, string request,
        string sample, bool values, string query, string? problem, Func<string, string?> attempt,
        CancellationToken cancel, HttpClient? client = null, Action<string>? stage = null,
        GridModel? table = null)
    {
        var messages = new JsonArray(
            SqlAssistant.Message("system", Instructions(format)),
            SqlAssistant.Message("user", Question(request, sample, values, query, problem, table)));

        TransformAnswer answer = new(null, "The service sent no query.");
        for (int tries = 0; tries < 2; tries++)
        {
            stage?.Invoke(tries == 0 ? "Waiting for the model's query..." : "That query failed. Waiting for a corrected one...");
            // The list is copied: a message array can belong to only one request body.
            var (reply, error) = await SqlAssistant.ChatAsync(settings, (JsonArray)messages.DeepClone(), cancel, client);
            if (reply == null) return answer.Query == null ? new(null, error) : answer;

            string written = Extract(reply);
            stage?.Invoke("Trying the query...");
            string? wrong = await Task.Run(() => attempt(written), cancel);
            answer = new(written, wrong);
            if (wrong == null) break;

            messages.Add((JsonNode)SqlAssistant.Message("assistant", reply));
            messages.Add((JsonNode)SqlAssistant.Message("user",
                Question(request, sample, values, written, wrong, table) + "\nReply with a corrected query only."));
        }
        return answer;
    }
}
