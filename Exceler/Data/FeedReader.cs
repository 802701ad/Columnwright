using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using CsToml.Error;

namespace Exceler;

/// <summary>Fields and rows, all as text: what a feed holds once its format has been taken off.</summary>
internal sealed record Feed(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows);

/// <summary>Reads JSON, XML, TOML or CSV dataas described by an <see cref="ExternalSource"/>.</summary>
/// <exception cref="FormatException">Every problem with the data is reported as one of these.</exception>
internal static class FeedReader
{
    public static Feed Read(string text, ExternalSource source)
    {
        var rows = source.Format switch
        {
            "json" => ReadJson(text, source),
            "xml" => ReadXml(text, source),
            "toml" => ReadToml(text),
            "csv" => ReadCsv(text),
            _ => throw new FormatException($"Unknown format '{source.Format}'.")
        };

        // The union of the field names, in the order first seen; a row without one is blank there.
        var names = new List<string>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
            foreach (var (name, _) in row)
                if (index.TryAdd(name, names.Count))
                    names.Add(name);

        var nulls = new HashSet<string>(source.Nulls, StringComparer.Ordinal);
        var cells = new List<string[]>(rows.Count);
        foreach (var row in rows)
        {
            var values = new string[names.Count];
            Array.Fill(values, string.Empty);
            foreach (var (name, value) in row)
            {
                if (nulls.Contains(value.Trim())) continue;
                // Data from outside is never run: a leading '=' is escaped. (TOML may have escaped it already.)
                bool escaped = source.Format == "toml" && value.StartsWith("==", StringComparison.Ordinal);
                values[index[name]] = value.StartsWith('=') && !escaped ? "=" + value : value;
            }
            cells.Add(values);
        }
        return new Feed(Headers(names), cells);
    }

    /// <summary>Field names as usable column names: tidied, unique, and never ID (another system's IDs are not ours).</summary>
    private static List<string> Headers(IReadOnlyList<string> names)
    {
        var headers = new List<string>(names.Count);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in names)
        {
            string header = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (header.Length == 0) header = $"Column{headers.Count + 1}";
            if (RowIds.IsIdColumn(header)) header = "Source ID";
            string name = header;
            for (int i = 2; !taken.Add(name); i++) name = $"{header} {i}";
            headers.Add(name);
        }
        return headers;
    }

    // ── Messages ────────────────────────────────────────────────────────

    private static bool LooksLikeWebPage(string text)
    {
        string start = text.TrimStart();
        return start.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
               start.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What arrived, for data that couldn't be read: its beginning, and the format it looks to be.</summary>
    private static string Received(string text, string format)
    {
        string start = string.Join(' ', text[..Math.Min(text.Length, 400)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (start.Length == 0) return "\nNothing was received.";
        if (start.Length > 120) start = start[..120] + "...";
        string hint = LooksLikeWebPage(text) ? "\nThat is a web page, not data: check the source address."
            : start[0] == '<' && format != "xml" ? "\nThat looks like XML: set the format to xml, or ask the service for another."
            : start[0] == '{' && format != "json" ? "\nThat looks like JSON: set the format to json."
            : string.Empty;
        return $"\nThe data begins: {start}{hint}";
    }

    private static string Listed(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(20)) + (names.Count > 20 ? ", ..." : string.Empty);

    private static string Describe(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Any()
            ? "an object with: " + Listed(element.EnumerateObject().Select(p => p.Name).ToList())
            : "an empty object",
        JsonValueKind.Array => "an array",
        JsonValueKind.String => "a text",
        JsonValueKind.Number => "a number",
        JsonValueKind.Null => "null",
        _ => "true or false"
    };

    /// <summary>The paths, a few levels down, that would do as 'rows' for the records layout.</summary>
    private static IEnumerable<string> ArraysOfObjects(JsonElement element, string path, int depth)
    {
        if (element.ValueKind != JsonValueKind.Object || depth > 2) yield break;
        foreach (var property in element.EnumerateObject())
        {
            string here = path + property.Name;
            if (property.Value.ValueKind == JsonValueKind.Array && property.Value.GetArrayLength() > 0 &&
                property.Value[0].ValueKind == JsonValueKind.Object)
                yield return here;
            foreach (string below in ArraysOfObjects(property.Value, here + ".", depth + 1))
                yield return below;
        }
    }

    // ── JSON ────────────────────────────────────────────────────────────

    private static List<List<(string, string)>> ReadJson(string text, ExternalSource source)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new FormatException("The data is not valid JSON: " + ex.Message + Received(text, "json"), ex);
        }

        using (document)
        {
            var data = Walk(document.RootElement, source.Rows);
            return source.Layout switch
            {
                "records" => Records(data),
                "table" => Table(data),
                "keyed" => Keyed(data),
                "arrays" => Arrays(data),
                _ => throw new FormatException($"Unknown layout '{source.Layout}'.")
            };
        }
    }

    /// <summary>Follows a path such as <c>Results.series[0].data</c>; an empty path is the whole document.</summary>
    private static JsonElement Walk(JsonElement element, string path)
    {
        foreach (string part in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int bracket = part.IndexOf('[');
            string name = bracket < 0 ? part : part[..bracket];
            if (name.Length > 0 &&
                (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var found)))
                throw new FormatException($"rows = \"{path}\": the data has no '{name}' there; there is {Describe(element)}.");
            if (name.Length > 0) element = element.GetProperty(name);

            for (string rest = bracket < 0 ? string.Empty : part[bracket..]; rest.Length > 0;)
            {
                int end = rest.IndexOf(']');
                if (rest[0] != '[' || end < 0 || !int.TryParse(rest[1..end], out int i) || i < 0)
                    throw new FormatException($"rows = \"{path}\": '{part}' is not a name or a name with [number].");
                if (element.ValueKind != JsonValueKind.Array || i >= element.GetArrayLength())
                    throw new FormatException($"rows = \"{path}\": there is no element {i} of '{name}'.");
                element = element[i];
                rest = rest[(end + 1)..];
            }
        }
        return element;
    }

    private static string Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Number => value.GetRawText(), // exactly as written
        JsonValueKind.True => "1",
        JsonValueKind.False => "0",
        JsonValueKind.Null => string.Empty,
        JsonValueKind.Array when value.EnumerateArray().All(v => v.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) =>
            string.Join(", ", value.EnumerateArray().Select(Scalar)),
        _ => value.GetRawText()
    };

    /// <summary>The fields of an object; those of an object inside it are named outer.inner.</summary>
    private static void Flatten(JsonElement element, string prefix, List<(string, string)> into)
    {
        foreach (var property in element.EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.Object)
                Flatten(property.Value, prefix + property.Name + ".", into);
            else
                into.Add((prefix + property.Name, Scalar(property.Value)));
    }

    private static List<List<(string, string)>> Records(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Array)
        {
            var arrays = ArraysOfObjects(data, string.Empty, 0).Take(5).ToList();
            throw new FormatException($"The records layout needs an array of objects, but 'rows' points at {Describe(data)}." +
                (arrays.Count == 0 ? string.Empty : $"\nTry setting rows to: {string.Join(" or ", arrays)}"));
        }
        var rows = new List<List<(string, string)>>();
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new FormatException(
                    $"The records layout needs an array of objects, but element {rows.Count} is {Describe(item)}.");
            var row = new List<(string, string)>();
            Flatten(item, string.Empty, row);
            rows.Add(row);
        }
        return rows;
    }

    private static List<List<(string, string)>> Table(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("columns", out var columns) || columns.ValueKind != JsonValueKind.Array ||
            !data.TryGetProperty("rows", out var items) || items.ValueKind != JsonValueKind.Array)
            throw new FormatException(
                $"The table layout needs an object with \"columns\" and \"rows\" arrays, but 'rows' points at {Describe(data)}.");

        var names = columns.EnumerateArray().Select(Scalar).ToList();
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Count)
            throw new FormatException("\"columns\" names a column twice.");

        var rows = new List<List<(string, string)>>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != names.Count)
                throw new FormatException($"Row {rows.Count + 1} does not have {names.Count} values.");
            rows.Add(item.EnumerateArray().Select((v, i) => (names[i], Scalar(v))).ToList());
        }
        return rows;
    }

    private static List<List<(string, string)>> Keyed(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
            throw new FormatException($"The keyed layout needs an object, but 'rows' points at {Describe(data)}.");
        var rows = new List<List<(string, string)>>();
        foreach (var property in data.EnumerateObject())
        {
            var row = new List<(string, string)> { ("Key", property.Name) };
            if (property.Value.ValueKind == JsonValueKind.Object)
                Flatten(property.Value, string.Empty, row);
            else
                row.Add(("Value", Scalar(property.Value)));
            rows.Add(row);
        }
        return rows;
    }

    private static List<List<(string, string)>> Arrays(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
            throw new FormatException($"The arrays layout needs an object of arrays, but 'rows' points at {Describe(data)}.");
        var arrays = data.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array).ToList();
        if (arrays.Count == 0)
            throw new FormatException($"The arrays layout found no arrays: 'rows' points at {Describe(data)}.");

        int length = arrays[0].Value.GetArrayLength();
        if (arrays.Any(a => a.Value.GetArrayLength() != length))
            throw new FormatException("The arrays are not all the same length.");

        var rows = Enumerable.Range(0, length).Select(_ => new List<(string, string)>()).ToList();
        foreach (var array in arrays)
        {
            int r = 0;
            foreach (var value in array.Value.EnumerateArray())
                rows[r++].Add((array.Name, Scalar(value)));
        }
        return rows;
    }

    // ── XML ─────────────────────────────────────────────────────────────

    private static List<List<(string, string)>> ReadXml(string text, ExternalSource source)
    {
        XDocument document;
        try
        {
            // The default reader settings refuse a DTD, and with it entity tricks.
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new FormatException("The data is not valid XML: " + ex.Message + Received(text, "xml"), ex);
        }

        var root = document.Root!;
        var path = source.Rows
            .Split(source.Rows.Contains('/') ? '/' : '.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (path.Count > 0 && path[0] == root.Name.LocalName) path.RemoveAt(0);

        IEnumerable<XElement> elements = path.Count == 0 && source.Rows.Trim().Length == 0 ? root.Elements() : new[] { root };
        foreach (string name in path)
        {
            var parents = elements.ToList();
            elements = parents.SelectMany(e => e.Elements().Where(child => child.Name.LocalName == name)).ToList();
            if (!elements.Any())
            {
                var found = parents.SelectMany(e => e.Elements()).Select(e => e.Name.LocalName).Distinct().ToList();
                throw new FormatException($"rows = \"{source.Rows}\": there is no <{name}> inside <{parents[0].Name.LocalName}>" +
                    (found.Count == 0 ? ", which holds no elements." : $"; it holds: {Listed(found)}."));
            }
        }

        return elements.Select(element =>
        {
            var fields = new List<(string, string)>();
            Fields(element, string.Empty, fields);
            // An element named more than once in a row has its values joined.
            return fields.GroupBy(f => f.Item1)
                .Select(g => (g.Key, string.Join(", ", g.Select(f => f.Item2))))
                .ToList();
        }).ToList();
    }

    private static void Fields(XElement element, string prefix, List<(string, string)> into)
    {
        foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration))
            into.Add((prefix + attribute.Name.LocalName, attribute.Value));

        foreach (var child in element.Elements())
            if (child.HasElements || child.Attributes().Any(a => !a.IsNamespaceDeclaration))
                Fields(child, prefix + child.Name.LocalName + ".", into);
            else
                into.Add((prefix + child.Name.LocalName, child.Value));

        if (!element.HasElements && element.Value.Length > 0)
            into.Add((prefix.Length == 0 ? "Value" : prefix.TrimEnd('.'), element.Value));
    }

    // ── CSV ─────────────────────────────────────────────────────────────

    /// <summary>The first line names the columns; commas, semicolons or tabs separate them, whichever it has most of.</summary>
    private static List<List<(string, string)>> ReadCsv(string text)
    {
        text = text.TrimStart('\r', '\n');
        // Any text parses as CSV, so a web page (an error or sign-in page, say) has to be caught by its start.
        if (LooksLikeWebPage(text)) throw new FormatException("The data is not CSV." + Received(text, "csv"));
        var lines = DelimitedText.Parse(text, DelimitedText.DetectDelimiter(TextLines.NormalizeNewlines(text)))
            .Where(line => line.Any(v => v.Trim().Length > 0)) // lines with nothing on them are not rows
            .ToList();
        if (lines.Count == 0) return new();

        // Columns after the last one that has a name or a value are only trailing delimiters.
        int width = lines.Max(line => line.Length);
        while (width > 0 && lines.All(line => line.Length < width || line[width - 1].Trim().Length == 0)) width--;

        // Every column needs a name of its own, or the values of two would land in one.
        var names = new List<string>(width);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        for (int c = 0; c < width; c++)
        {
            string header = c < lines[0].Length ? lines[0][c].Trim() : string.Empty;
            if (header.Length == 0) header = $"Column{c + 1}";
            string name = header;
            for (int i = 2; !taken.Add(name); i++) name = $"{header} {i}";
            names.Add(name);
        }

        var rows = new List<List<(string, string)>>(lines.Count - 1);
        foreach (var line in lines.Skip(1))
        {
            // A short line is blank at the end; a long one means the columns don't line up.
            if (line.Skip(lines[0].Length).Any(v => v.Trim().Length > 0))
                throw new FormatException($"Row {rows.Count + 1} of the CSV data has more values than there are column names.");
            rows.Add(names.Select((name, c) => (name, c < line.Length ? line[c] : string.Empty)).ToList());
        }
        return rows;
    }

    // ── TOML ────────────────────────────────────────────────────────────

    private static List<List<(string, string)>> ReadToml(string text)
    {
        try
        {
            var model = GridTomlSerializer.ReadRowsOnly(text);
            return Enumerable.Range(0, model.RowCount)
                .Select(r => model.Columns.Select((c, i) => (c.Header, model.GetSource(r, i))).ToList())
                .ToList();
        }
        catch (Exception ex) when (ex is CsTomlSerializeException or CsTomlException)
        {
            throw new FormatException(
                "The data is not valid TOML: " + GridTomlSerializer.FormatErrorMessage(ex) + Received(text, "toml"), ex);
        }
    }
}
