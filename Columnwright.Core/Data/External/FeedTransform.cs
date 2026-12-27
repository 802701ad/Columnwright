using System.Data.SQLite;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;
using System.Xml;
using System.Xml.Linq;

namespace Columnwright;

/// <summary>
/// Makes rows from data of any shape with a SQL query, the <c>transform</c> setting of an <see cref="ExternalSource"/>.
/// </summary>
/// <remarks>
/// The query sees JSON as <c>@body</c>, XML as <c>@body</c> turned into JSON, and CSV, a sheet or TOML as a table called
/// <c>data</c>. It runs in an empty database of its own and may only read: it can come from someone else's workbook.
/// </remarks>
internal static class FeedTransform
{
    private const int MaxRows = 500_000;
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>What the query is given as <c>@body</c>.</summary>
    /// <exception cref="FormatException">The data is not what the format says.</exception>
    public static string Body(string text, string format)
    {
        try
        {
            if (format == "json")
            {
                using var _ = JsonDocument.Parse(text);
                return text;
            }
            if (format != "xml") return text;
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { XmlResolver = null });
            var root = XDocument.Load(reader).Root!;
            return new JsonObject { [root.Name.LocalName] = ToJson(root) }.ToJsonString(Indented);
        }
        catch (Exception ex) when (ex is JsonException or XmlException)
        {
            throw new FormatException($"The data is not valid {format.ToUpperInvariant()}: {ex.Message}{FeedReader.Received(text, format)}", ex);
        }
    }

    /// <summary><see cref="Body"/> laid out for reading.</summary>
    public static string Readable(string text, string format)
    {
        string body = Body(text, format);
        if (format != "json") return body;
        using var document = JsonDocument.Parse(body);
        return JsonSerializer.Serialize(document.RootElement, Indented);
    }

    // Attributes become "@name" and text beside them "#text". An element that only holds text is a string; one with
    // attributes or elements is always in an array, so that a query works whether there is one of them or many.
    private static JsonNode ToJson(XElement element)
    {
        var made = new JsonObject();
        foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration))
            made["@" + attribute.Name.LocalName] = attribute.Value;

        foreach (var group in element.Elements().GroupBy(e => e.Name.LocalName))
        {
            var children = group.ToList();
            bool plain = children.All(c => !c.HasElements && !c.Attributes().Any(a => !a.IsNamespaceDeclaration));
            made[group.Key] = plain && children.Count == 1
                ? JsonValue.Create(children[0].Value)
                : new JsonArray(children.Select(c => plain ? JsonValue.Create(c.Value) : ToJson(c)).ToArray());
        }

        string own = string.Concat(element.Nodes().OfType<XText>().Select(t => t.Value)).Trim();
        if (own.Length > 0) made["#text"] = own;
        return made;
    }

    /// <summary>Runs the query. <paramref name="table"/> holds the columns and rows of CSV or TOML data.</summary>
    /// <exception cref="FormatException">The query fails, or is not allowed.</exception>
    public static List<List<(string, string)>> Run(string query, string body, List<List<(string, string)>>? table,
        CancellationToken cancel = default)
    {
        try
        {
            using var db = new SQLiteConnection("Data Source=:memory:");
            db.Open();
            if (table != null) Load(db, table);

            // From here on, only reading: no other files, no settings, no changes.
            db.Authorize += (_, e) => e.ReturnCode =
                e.ActionCode is SQLiteAuthorizerActionCode.Select or SQLiteAuthorizerActionCode.Read
                    or SQLiteAuthorizerActionCode.Function or SQLiteAuthorizerActionCode.Recursive
                    ? SQLiteAuthorizerReturnCode.Ok
                    : SQLiteAuthorizerReturnCode.Deny;

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeLimit);
            using var stop = limit.Token.Register(db.Cancel);

            using var command = db.CreateCommand();
            command.CommandText = query;
            command.Parameters.AddWithValue("@body", body);
            try
            {
                using var reader = command.ExecuteReader();
                if (reader.FieldCount == 0) throw new FormatException("The query has to be a query: SELECT ...");

                var names = new List<string>(reader.FieldCount);
                for (int c = 0; c < reader.FieldCount; c++)
                {
                    string name = reader.GetName(c);
                    for (int i = 2; names.Contains(name); i++) name = $"{reader.GetName(c)} {i}";
                    names.Add(name);
                }

                var rows = new List<List<(string, string)>>();
                while (reader.Read())
                {
                    limit.Token.ThrowIfCancellationRequested();
                    if (rows.Count == MaxRows) throw new FormatException($"The query gives more than {MaxRows:N0} rows.");
                    rows.Add(names.Select((name, c) => (name, Text(reader.GetValue(c)))).ToList());
                }
                return rows;
            }
            catch (Exception ex) when (limit.IsCancellationRequested && ex is SQLiteException or OperationCanceledException)
            {
                cancel.ThrowIfCancellationRequested();
                throw new FormatException($"The query ran for more than {TimeLimit.TotalSeconds} seconds.", ex);
            }
        }
        catch (SQLiteException ex)
        {
            throw new FormatException("The query failed: " + ex.Message.ReplaceLineEndings(" "), ex);
        }
    }

    private static string Text(object value) => value switch
    {
        DBNull => string.Empty,
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        bool flag => flag ? "1" : "0",
        byte[] => throw new FormatException("The query gives binary data, which a cell can't hold."),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    private static void Load(SQLiteConnection db, List<List<(string, string)>> rows)
    {
        var names = rows.SelectMany(r => r.Select(f => f.Item1)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) names.Add("Column1");
        static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.CommandText = $"CREATE TABLE data ({string.Join(", ", names.Select(n => Quote(n) + " TEXT"))})";
        command.ExecuteNonQuery();

        command.CommandText = $"INSERT INTO data VALUES ({string.Join(", ", names.Select((_, i) => "@p" + i))})";
        var values = names.Select((_, i) => new SQLiteParameter("@p" + i)).ToArray();
        command.Parameters.AddRange(values);
        foreach (var row in rows)
        {
            var fields = row.GroupBy(f => f.Item1, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Item2, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < values.Length; i++) values[i].Value = fields.GetValueOrDefault(names[i], string.Empty);
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }
}
