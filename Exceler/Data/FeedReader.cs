using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using CsToml.Error;

namespace Exceler;

/// <summary>Fields and rows, all as text: what a feed holds once its format has been taken off.</summary>
internal sealed record Feed(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows);

/// <summary>Reads JSON, XML or TOML data as described by an <see cref="ExternalSource"/>.</summary>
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
            throw new FormatException("The data is not valid JSON: " + ex.Message, ex);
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
                (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element)))
                throw new FormatException($"rows = \"{path}\": the data has no '{name}' there.");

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
            throw new FormatException("The records layout needs an array of objects. Check 'rows'.");
        var rows = new List<List<(string, string)>>();
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new FormatException("The records layout needs an array of objects. Check 'rows'.");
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
            throw new FormatException("The table layout needs an object with \"columns\" and \"rows\" arrays.");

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
            throw new FormatException("The keyed layout needs an object. Check 'rows'.");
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
            throw new FormatException("The arrays layout needs an object of arrays. Check 'rows'.");
        var arrays = data.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array).ToList();
        if (arrays.Count == 0) throw new FormatException("There are no arrays there. Check 'rows'.");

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
            throw new FormatException("The data is not valid XML: " + ex.Message, ex);
        }

        var root = document.Root!;
        var path = source.Rows
            .Split(source.Rows.Contains('/') ? '/' : '.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (path.Count > 0 && path[0] == root.Name.LocalName) path.RemoveAt(0);

        IEnumerable<XElement> elements = path.Count == 0 && source.Rows.Trim().Length == 0 ? root.Elements() : new[] { root };
        foreach (string name in path)
            elements = elements.SelectMany(e => e.Elements().Where(child => child.Name.LocalName == name));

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
            throw new FormatException("The data is not valid TOML: " + GridTomlSerializer.FormatErrorMessage(ex), ex);
        }
    }
}
