using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Exceler;

/// <summary>The service that writes queries: any OpenAI-compatible chat endpoint that needs no key.</summary>
internal sealed record SqlAssistantSettings(string Url, string Model)
{
    /// <summary>
    /// Kilo Gateway's free models, which need no account. They may log what is sent, which the window says.
    /// </summary>
    public static readonly SqlAssistantSettings Default = new("https://ai-gateway.kilo.ai/api/v1", "kilo-auto/free");

    /// <summary>Whether the service is one whose free models may keep what is sent to them.</summary>
    public bool MayLog => new Uri(Url).Host.EndsWith("kilo.ai", StringComparison.OrdinalIgnoreCase);

    public static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Exceler", "ai.json");

    /// <summary>
    /// The defaults, changed by the user's own file <c>{"url": "...", "model": "..."}</c> if there is one. A file that
    /// can't be used is an error and not ignored: it may name a local server so that nothing leaves the machine.
    /// The settings are never read from the open database, which may be someone else's.
    /// </summary>
    public static (SqlAssistantSettings? Settings, string? Error) Load(string path)
    {
        if (!File.Exists(path)) return (Default, null);
        try
        {
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            string url = json["url"]?.GetValue<string>() ?? Default.Url;
            string model = json["model"]?.GetValue<string>() ?? Default.Model;

            // plain http only to this machine
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
                return (null, $"In {path}, url must be an https address, or http on this computer.");
            return (new SqlAssistantSettings(url, model), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or InvalidOperationException or NullReferenceException or FormatException)
        {
            return (null, $"Could not read {path}: {ex.Message}");
        }
    }
}

/// <summary>One of <see cref="Sql"/> and <see cref="Error"/> is set.</summary>
internal sealed record SqlAnswer(string? Sql, string? Error);

/// <summary>Asks the service for one query answering a question about the tables in a data dictionary.</summary>
internal static class SqlAssistant
{
    private const string Instructions =
        "You write SQLite queries. Reply with one SQLite SELECT statement answering the question, and nothing else. " +
        "Use only the tables and columns in the data dictionary, and double-quote every identifier. " +
        "If the question can't be answered from them, reply with only a SQL comment saying why.";

    public const string CopyInstead = "You can also use Copy Prompt to copy the request to your own assistant.";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    // Redirects are not followed, so the question and table names only go to the address that is shown.
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan // each request sets its own limit
    };

    /// <summary>Cancelling <paramref name="cancel"/> throws; every other failure is reported in the answer.</summary>
    public static async Task<SqlAnswer> AskAsync(SqlAssistantSettings settings, string dictionary, string question,
        CancellationToken cancel, HttpClient? client = null)
    {
        var (reply, error) = await ChatAsync(settings, new JsonArray(
            Message("system", Instructions),
            Message("user", Request(dictionary, question))), cancel, client);
        if (reply == null) return Failed(error!);

        string sql = ExtractSql(reply);
        return sql.Length > 0 ? new SqlAnswer(sql, null) : Failed("The AI sent an empty answer.");
    }

    private static string Request(string dictionary, string question) => $"{dictionary}\nQUESTION: {question}";

    /// <summary>The same request as one text, to paste into the user's own assistant.</summary>
    public static string Prompt(string dictionary, string question) =>
        (Instructions + "\n\n" + Request(dictionary, question)).ReplaceLineEndings("\r\n");

    internal static JsonObject Message(string role, string content) => new() { ["role"] = role, ["content"] = content };

    /// <summary>Sends a conversation and gives the next reply, or says why there is none.</summary>
    internal static async Task<(string? Reply, string? Error)> ChatAsync(SqlAssistantSettings settings, JsonArray messages,
        CancellationToken cancel, HttpClient? client = null, TimeSpan? patience = null)
    {
        var body = new JsonObject
        {
            ["model"] = settings.Model,
            ["messages"] = messages,
            ["max_tokens"] = 8000
        };

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(patience ?? Timeout);
        try
        {
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await (client ?? Client).PostAsync(
                settings.Url.TrimEnd('/') + "/chat/completions", content, limit.Token);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return (null, $"The {(settings.MayLog ? "free " : "")}AI service has reached its limit for your connection." +
                    Wait(response.Headers.RetryAfter?.Delta));
            if (!response.IsSuccessStatusCode)
                return (null, $"The AI refused the request ({(int)response.StatusCode} {response.ReasonPhrase}).");

            return Read(await response.Content.ReadAsStringAsync(limit.Token));
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return (null, "The AI did not answer in time.");
        }
        catch (HttpRequestException ex)
        {
            return (null, $"Could not reach the AI: {ex.Message}");
        }
    }

    private static (string? Reply, string? Error) Read(string response)
    {
        try
        {
            var choice = JsonNode.Parse(response)!["choices"]![0]!;
            if (choice["finish_reason"]?.GetValue<string>() == "length")
                return (null, "The AI's answer was cut off. Try asking for less.");

            string reply = choice["message"]!["content"]?.GetValue<string>() ?? string.Empty;
            return reply.Trim().Length > 0 ? (reply, null) : (null, "The AI sent an empty answer.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NullReferenceException
                                       or ArgumentOutOfRangeException or FormatException)
        {
            return (null, "The AI's answer could not be read.");
        }
    }
    /// <summary>The query in a reply, which may be fenced as Markdown code.</summary>
    internal static string ExtractSql(string reply)
    {
        var fence = Regex.Match(reply, @"```[A-Za-z]*[ \t]*\r?\n(.*?)```", RegexOptions.Singleline);
        return (fence.Success ? fence.Groups[1].Value : reply).Trim().ReplaceLineEndings("\r\n");
    }

    // The service says how long, which may be far longer than it documents.
    private static string Wait(TimeSpan? delay) => delay switch
    {
        null => " Try again later.",
        { TotalMinutes: <= 1 } => " Wait a minute and try again.",
        { TotalHours: <= 1 } d => $" Try again in {Math.Ceiling(d.TotalMinutes)} minutes.",
        { TotalDays: <= 1 } d => $" Try again in {Math.Ceiling(d.TotalHours)} hours.",
        { } d => $" It says to try again in {Math.Ceiling(d.TotalDays)} days."
    };

    private static SqlAnswer Failed(string what) => new(null, $"{what} {CopyInstead}");
}
