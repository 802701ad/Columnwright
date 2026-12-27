using System.Text;
using CsToml.Error;

namespace Columnwright;

/// <summary>Fields and rows, all as text: what a feed holds once its format has been taken off.</summary>
internal sealed record Feed(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)
{
    /// <summary>How the columns that were converted are best shown.</summary>
    public IReadOnlyDictionary<string, ColumnFormat> Formats { get; init; } = new Dictionary<string, ColumnFormat>();

    /// <summary>What the user should know about the conversion, a sentence each.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The same with the dates and amounts of some columns as a cell stores them. Values that aren't written as said stay as
    /// they are, and are noted.
    /// </summary>
    /// <param name="convert">Entries of <see cref="ExternalSource.Convert"/>.</param>
    /// <exception cref="FormatException">There is no such column, or it has amounts in several currencies.</exception>
    public Feed Converted(IReadOnlyList<string> convert)
    {
        if (convert.Count == 0) return this;

        var rows = Rows.Select(r => (string[])r.Clone()).ToList();
        var formats = new Dictionary<string, ColumnFormat>(Formats);
        var notes = new List<string>(Notes);
        foreach (string entry in convert)
        {
            var (name, how) = ColumnReading.Parse(entry) ?? throw new FormatException($"'{entry}' is not a conversion.");
            int column = Enumerable.Range(0, Columns.Count)
                .FirstOrDefault(c => Columns[c].Equals(name, StringComparison.OrdinalIgnoreCase), -1);
            if (column < 0)
                throw new FormatException($"There is no column '{name}' to convert.\nThe columns there are: {string.Join(", ", Columns)}");

            var values = Rows.Select(r => r[column]).Where(v => v.Trim().Length > 0).ToList();
            if (!ColumnReading.IsDate(how) && ColumnReading.Currencies(values) is { Count: > 1 } several)
                throw new FormatException($"{Columns[column]} has amounts in several currencies ({string.Join(", ", several)}), " +
                    "which plain numbers would mix up.");
            if (ColumnReading.FormatFor(values, how) is { } format) formats[Columns[column]] = format;

            var left = new List<string>();
            foreach (var row in rows)
            {
                if (row[column].Trim().Length == 0) continue;
                if (ColumnReading.Read(row[column], how) is { } made) row[column] = made;
                else left.Add(row[column]);
            }
            if (left.Count > 0)
                notes.Add($"{Columns[column]}: {left.Count:N0} left as text, not being written \"{ColumnReading.Name(how)}\" " +
                    $"({string.Join(", ", left.Distinct().Take(3).Select(v => v.Length > 30 ? v[..30] + "..." : v))}).");
        }
        return this with { Rows = rows, Formats = formats, Notes = notes };
    }
}

/// <summary>
/// Makes rows from JSON, XML, TOML, CSV or a sheet as an <see cref="ExternalSource"/> says: with its query, or, for those
/// that are rows already, as they are.
/// </summary>
/// <exception cref="FormatException">Every problem with the data is reported as one of these.</exception>
internal static class FeedReader
{
    public const string NoQuery =
        "This source has no query to make rows from the data. In Table > External Source..., generate or write one on step 3.";

    public static Feed Read(string text, ExternalSource source, CancellationToken cancel = default)
    {
        bool queried = source.Transform.Trim().Length > 0;
        List<List<(string, string)>> rows;
        if (source.Format is "json" or "xml")
        {
            string body = FeedTransform.Body(text, source.Format);
            rows = queried ? FeedTransform.Run(source.Transform, body, null, cancel) : throw new FormatException(NoQuery);
        }
        else
        {
            rows = source.Format switch
            {
                "toml" => ReadToml(text),
                "csv" => ReadCsv(text, null),
                "xlsx" => ReadCsv(text, ','), // which is what fetching it gives
                _ => throw new FormatException($"Unknown format '{source.Format}'.")
            };
            if (queried) rows = FeedTransform.Run(source.Transform, text, rows, cancel);
        }

        // The union of the field names, in the order first seen; a row without one is blank there.
        var names = new List<string>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
            foreach (var (name, _) in row)
                if (index.TryAdd(name, names.Count))
                    names.Add(name);

        var cells = new List<string[]>(rows.Count);
        foreach (var row in rows)
        {
            var values = new string[names.Count];
            Array.Fill(values, string.Empty);
            foreach (var (name, value) in row)
            {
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
    internal static string Received(string text, string format)
    {
        string start = string.Join(' ', text[..Math.Min(text.Length, 400)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (start.Length == 0) return "\nNothing was received.";
        if (start.Length > 120) start = start[..120] + "...";
        string hint = LooksLikeWebPage(text) ? "\nThat is a web page, not data: check the source address."
            : text.StartsWith("PK", StringComparison.Ordinal) && format != "xlsx" ? "\nThat looks like an Excel workbook: set the format to xlsx."
            : start[0] == '<' && format != "xml" ? "\nThat looks like XML: set the format to xml, or ask the service for another."
            : start[0] == '{' && format != "json" ? "\nThat looks like JSON: set the format to json."
            : string.Empty;
        return $"\nThe data begins: {start}{hint}";
    }
    // ── CSV ─────────────────────────────────────────────────────────────

    /// <summary>The first line names the columns; commas, semicolons or tabs separate them, whichever it has most of.</summary>
    private static List<List<(string, string)>> ReadCsv(string text, char? delimiter)
    {
        text = text.TrimStart('\r', '\n');
        // Any text parses as CSV, so a web page (an error or sign-in page, say) has to be caught by its start.
        if (delimiter == null && (LooksLikeWebPage(text) || text.StartsWith("PK\u0003\u0004", StringComparison.Ordinal)))
            throw new FormatException("The data is not CSV." + Received(text, "csv"));
        var lines = DelimitedText.Parse(text, delimiter ?? DelimitedText.DetectDelimiter(TextLines.NormalizeNewlines(text)))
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
