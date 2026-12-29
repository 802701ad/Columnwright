using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>One of <see cref="Sql"/> and <see cref="Error"/> is set.</summary>
internal sealed record SqlAnswer(string? Sql, string? Error);

/// <summary>Asks the service for one query answering a question about the tables in a data dictionary.</summary>
internal static class SqlAssistant
{
    private const string Instructions =
        "You write SQLite queries. Reply with one SQLite SELECT statement answering the question, and nothing else. " +
        "Use only the tables and columns in the data dictionary, and double-quote every identifier. " +
        "Only if the question asks for a chart, put one line above the statement such as " +
        "-- chart: line x=Month y=Total split=\"Sales region\" " +
        "(the type is column, bar, line or scatter; stacked may follow it; x, y and split name columns of the result, y one or " +
        "more separated by commas, and split is optional and needs a single y), and order the rows as the chart should show them. " +
        "If the question can't be answered from them, reply with only a SQL comment saying why.";

    /// <summary>Cancelling <paramref name="cancel"/> throws; every other failure is reported in the answer.</summary>
    public static async Task<SqlAnswer> AskAsync(AiSettings settings, string dictionary, string question,
        CancellationToken cancel, HttpClient? client = null)
    {
        var (reply, error) = await AiClient.ChatAsync(settings, new JsonArray(
            AiClient.Message("system", Instructions),
            AiClient.Message("user", Request(dictionary, question))), cancel, client);
        if (reply == null) return Failed(error!);

        string sql = ExtractSql(reply);
        return sql.Length > 0 ? new SqlAnswer(sql, null) : Failed("The AI sent an empty answer.");
    }

    private static string Request(string dictionary, string question) => $"{dictionary}\nQUESTION: {question}";

    /// <summary>The same request as one text, to paste into the user's own assistant.</summary>
    public static string Prompt(string dictionary, string question) =>
        (Instructions + "\n\n" + Request(dictionary, question)).ReplaceLineEndings("\r\n");

    /// <summary>The query in a reply, which may be fenced as Markdown code.</summary>
    internal static string ExtractSql(string reply)
    {
        var fence = Regex.Match(reply, @"```[A-Za-z]*[ \t]*\r?\n(.*?)```", RegexOptions.Singleline);
        return (fence.Success ? fence.Groups[1].Value : reply).Trim().ReplaceLineEndings("\r\n");
    }

    private static SqlAnswer Failed(string what) => new(null, $"{what} {AiClient.CopyInstead}");
}
